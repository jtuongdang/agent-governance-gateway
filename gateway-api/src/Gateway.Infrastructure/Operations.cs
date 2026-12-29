using Gateway.Application;
using Gateway.Domain;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using StackExchange.Redis;
namespace Gateway.Infrastructure;

public sealed partial class Store
{
    public async Task<Run> Owned(Call c, bool fresh)
    {
        var run = await Runs.AsNoTracking().SingleOrDefaultAsync(x => x.trace_id == c.Trace && x.agent_id == c.Who.Agent!.agent_id && x.user_id == c.Who.User.user_id)
            ?? throw new Fault(404, "NOT_FOUND");
        if (fresh && run.expires_at <= await Now()) throw new Fault(409, "TRACE_EXPIRED");
        return run;
    }
    public async Task<Reply> Result(Call c, Guid id, bool post = false)
    {
        var o = await Ops.AsNoTracking().SingleOrDefaultAsync(x => x.operation_id == id && x.trace_id == c.Trace && x.requested_by_user_id == c.Who.User.user_id && x.agent_id == c.Who.Agent!.agent_id)
            ?? throw new Fault(404, "NOT_FOUND");
        if (o.decision == "DENY") return new(403, new { code = o.reason_code, o.decision, o.policy_id, o.risk_tier, o.trace_id });
        c.Who.Need(o.tool_name);
        if (!c.Who.Agent!.tools.Contains(o.tool_name) || o.branch != c.Who.User.branch || o.department != c.Who.User.department) throw new Fault(403, "SCOPE_DENIED");
        var snapshot = await (from op in Ops.AsNoTracking()
                              join jobs in Jobs on op.operation_id equals jobs.operation_id into jj
                              from job in jj.DefaultIfEmpty()
                              join tickets in Tickets on op.operation_id equals tickets.operation_id into tt
                              from ticket in tt.DefaultIfEmpty()
                              where op.operation_id == id
                              select new { job, ticket }).SingleAsync();
        var j = snapshot.job;
        var t = snapshot.ticket;
        var status = t?.status switch { "PENDING" => "PENDING_APPROVAL", null => j?.status switch { "SUCCEEDED" => "EXECUTED", "FAILED" => "FAILED", _ => "EXECUTING" }, _ => t.status };
        bool waiting = status is "PENDING_APPROVAL" or "EXECUTING" or "APPROVED";
        var url = "/v1/operations/" + id;
        int http = post && waiting ? 202 : post && status == "FAILED" ? 409 : 200;
        return new(http, new
        {
            o.operation_id,
            o.trace_id,
            o.decision,
            o.policy_id,
            o.risk_tier,
            status,
            ticket_id = t?.ticket_id,
            expires_at = t?.expires_at,
            result = j?.response_body == null ? null : (JsonElement?)Parse(j.response_body),
            error_code = j?.error_code,
            reconciliation_required = j?.status == "RECONCILING",
            poll_url = url,
            poll_after_seconds = 2
        }, waiting ? url : null);
    }
}
public sealed partial class Engine(Store db, Orders orders) : IOperations
{
    static string Sign(string type, object data) => Canon.Mac(Store.Env("MAC_SECRET"), type + ":" + Canon.Json(data));
    static string Seal(Operation o, Ticket? t) => Sign("op1", new
    {
        o.operation_id,
        o.trace_id,
        o.agent_id,
        o.requested_by_user_id,
        o.idempotency_key,
        o.tool_name,
        o.resource_id,
        o.resource_version,
        o.resource_snapshot,
        o.branch,
        o.department,
        o.payload_hash,
        o.policy_epoch,
        o.decision,
        o.risk_tier,
        o.policy_id,
        o.policy_version,
        o.agent_version,
        o.user_version,
        o.tool_version,
        o.ai_rationale,
        o.delegation_expires_at,
        ticket_id = t?.ticket_id,
        expires_at = t?.expires_at
    });
    static Job Schedule(Operation o, Ticket? t, DateTime now) => new()
    {
        operation_id = o.operation_id,
        ticket_id = t?.ticket_id,
        downstream_key = t?.ticket_id ?? o.operation_id,
        next_attempt_at = now,
        send_deadline = o.delegation_expires_at < now.AddMinutes(2) ? o.delegation_expires_at : now.AddMinutes(2)
    };
    static readonly string LoopScript = """
        local n=tonumber(ARGV[1])
        if n>=tonumber(ARGV[2]) then return 0 end
        redis.call('SET',KEYS[1],n+1,'PXAT',ARGV[3])
        return 1
        """;
    public async Task<Reply> Execute(Call c, string name, string id)
    {
        var a = c.Who.Agent!;
        var u = c.Who.User;
        var run = await db.Owned(c, false);
        var reqHash = Canon.Hash(Canon.Json(new { c.Body, c.Trace, a.agent_id, u.user_id }));
        Task<Operation?> Find() => db.Ops.AsNoTracking().SingleOrDefaultAsync(x => x.idempotency_key == c.Key);
        Task<Reply> Replay(Operation existing) => existing.request_hash == reqHash ? db.Result(c, existing.operation_id, true) : throw new Fault(409, "KEY_REUSE");
        if (await Find() is { } prior) return await Replay(prior);
        if (run.expires_at <= await db.Now()) throw new Fault(409, "TRACE_EXPIRED");
        bool scope = a.tools.Contains(name) && u.permissions.Contains(name);
        var data = JsonSerializer.SerializeToElement(new { });
        if (scope)
        {
            var response = await orders.Send(id, u.branch, u.department, c.Trace);
            if (response.Item1 != 200) throw new Fault(response.Item1 == 404 ? 404 : 503, "ORDER_UNAVAILABLE");
            data = response.Item2;
        }
        var payload = Canon.Write(c.Body.GetProperty("args"));
        var hash = Canon.Hash(payload);
        Guid operationId;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await db.Lock("key:" + c.Key);
            if (await Find() is { } dup) return await Replay(dup);
            await db.Lock("policies");
            await db.Lock("trace:" + c.Trace);
            var tool = await db.Tools.SingleAsync(x => x.tool_name == name);
            var now = await db.Now();
            if (now >= run.expires_at || now >= c.Who.Expires) throw new Fault(409, "TRACE_EXPIRED");
            var n = await db.Ops.CountAsync(x => x.trace_id == c.Trace && x.tool_name == name && x.payload_hash == hash);
            string key = $"agg:{{{a.agent_id}}}:loop:{c.Trace}:{name}:{hash}";
            if ((int)await db.Redis.ScriptEvaluateAsync(LoopScript, [key], [n, a.loop_limit, new DateTimeOffset(run.expires_at.AddMinutes(5)).ToUnixTimeMilliseconds()]) == 0)
            {
                await db.Audit(c.Trace, "LOOP_BLOCKED", new { name, hash }, c.Who); await tx.CommitAsync(); throw new Fault(429, "LOOP_LIMIT");
            }
            var d = scope && tool.enabled ? Risk.Evaluate(c.Who, name, c.Body.GetProperty("args"), data, await db.Policies.ToListAsync()) :
                new Decision("DENY", "FORBIDDEN", null, "SCOPE_DENIED");
            var op = new Operation
            {
                operation_id = Guid.NewGuid(),
                trace_id = c.Trace,
                requested_by_user_id = u.user_id,
                agent_id = a.agent_id,
                branch = u.branch,
                department = u.department,
                tool_name = name,
                idempotency_key = c.Key,
                request_hash = reqHash,
                frozen_payload = payload,
                payload_hash = hash,
                ai_rationale = c.Body.Str("ai_rationale", 1000),
                user_version = u.version,
                agent_version = a.version,
                tool_version = tool.version,
                policy_epoch = tool.policy_epoch,
                policy_id = d.Rule?.policy_id,
                policy_version = d.Rule?.version,
                decision = d.Code,
                risk_tier = d.Risk,
                reason_code = d.Reason,
                resource_id = id,
                resource_version = scope ? data.Num("version") : 0,
                resource_snapshot = Canon.Write(data),
                delegation_expires_at = c.Who.Expires,
                created_at = now
            };
            operationId = op.operation_id;
            Ticket? ticket = null;
            if (d.Code == "REQUIRE_APPROVAL")
            {
                ticket = Pause(op, run, now);
                db.Tickets.Add(ticket);
            }
            op.envelope_mac = Seal(op, ticket);
            db.Ops.Add(op);
            if (d.Code == "ALLOW") db.Jobs.Add(Schedule(op, null, now));
            bool suspend = false;
            if (d.Code == "DENY")
            {
                var window = now.AddMinutes(-5);
                var count = await db.Ops.CountAsync(x => x.agent_id == a.agent_id && x.agent_version == a.version &&
                    x.decision == "DENY" && x.created_at >= window);
                if (count >= 4)
                {
                    var current = await db.Agents.SingleAsync(x => x.agent_id == a.agent_id);
                    if (current.active && current.version == a.version) { current.active = false; suspend = true; }
                }
            }
            await db.Audit(c.Trace, "TOOL_RECEIVED", new { op.operation_id, op.payload_hash, u.user_id }, c.Who);
            await db.Audit(c.Trace, "POLICY_EVALUATED", new { op.operation_id, op.tool_name, op.decision, op.policy_id, op.policy_version, op.risk_tier, op.reason_code }, c.Who);
            if (suspend) await db.Audit(c.Trace, "AGENT_SUSPENDED", new { a.agent_id, reason = "FIVE_DENIALS_IN_5M", op.operation_id });
            if (ticket != null) await db.Audit(c.Trace, "TICKET_CREATED", new { ticket.ticket_id, op.operation_id, op.payload_hash }, c.Who);
            await tx.CommitAsync();
            db.ChangeTracker.Clear();
        }
        using var timeout = new CancellationTokenSource(2000);
        do
        {
            var r = await db.Result(c, operationId, true);
            if (r.Status != 202 || JsonSerializer.SerializeToElement(r.Body).Str("status") != "EXECUTING") return r;
            await Task.Delay(70);
        } while (!timeout.IsCancellationRequested);
        return await db.Result(c, operationId, true);
    }
    static Ticket Pause(Operation op, Run run, DateTime now) => new()
    {
        operation_id = op.operation_id,
        trace_id = op.trace_id,
        branch = op.branch,
        requested_by_user_id = op.requested_by_user_id,
        idempotency_key = op.idempotency_key,
        frozen_payload = op.frozen_payload,
        payload_hash = op.payload_hash,
        ai_rationale = op.ai_rationale,
        created_at = now,
        expires_at = new[] { op.delegation_expires_at, run.expires_at, now.AddMinutes(15) }.Min()
    };
}
