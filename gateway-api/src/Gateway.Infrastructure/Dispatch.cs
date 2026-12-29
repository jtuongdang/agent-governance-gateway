using Gateway.Domain;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
namespace Gateway.Infrastructure;

public sealed partial class Engine
{
    static void Integrity(Operation o, Ticket? t)
    {
        var invalid = new Fault(409, "PAYLOAD_INTEGRITY");
        if (!Canon.Same(Seal(o, t), o.envelope_mac) || !Canon.Same(Canon.Hash(o.frozen_payload), o.payload_hash) ||
           (o.decision == "REQUIRE_APPROVAL") != (t != null) || o.decision == "DENY" ||
           t != null && (o.frozen_payload != t.frozen_payload || t.payload_hash != o.payload_hash || t.requested_by_user_id != o.requested_by_user_id ||
             t.branch != o.branch || t.operation_id != o.operation_id || t.trace_id != o.trace_id || t.ai_rationale != o.ai_rationale)) throw invalid;
        var arg = JsonSerializer.Deserialize<JsonElement>(o.frozen_payload);
        if (Canon.Write(arg) != o.frozen_payload || Risk.Validate(o.tool_name, arg) != o.resource_id) throw invalid;
    }
    static string DecisionMac(Operation o, Ticket t) => Sign("approve1", new { o.envelope_mac, t.ticket_id, t.approver_id, t.approver_version, t.decision_reason, t.decided_at });
    async Task Check(Operation o, Ticket? t, bool approved)
    {
        Integrity(o, t);
        var u = await db.People.AsNoTracking().SingleAsync(x => x.user_id == o.requested_by_user_id);
        var a = await db.Agents.AsNoTracking().SingleAsync(x => x.agent_id == o.agent_id);
        var tool = await db.Tools.AsNoTracking().SingleAsync(x => x.tool_name == o.tool_name);
        if (!u.active || !a.active || u.version != o.user_version || a.version != o.agent_version || !u.permissions.Contains(o.tool_name) ||
            !a.tools.Contains(o.tool_name) || u.branch != o.branch || u.department != o.department) throw new Fault(409, "ACCESS_REVOKED");
        if (!tool.enabled || tool.version != o.tool_version || tool.policy_epoch != o.policy_epoch) throw new Fault(409, "POLICY_CHANGED");
        var d = Risk.Evaluate(new Actor(u, a, o.delegation_expires_at, false), o.tool_name, JsonSerializer.Deserialize<JsonElement>(o.frozen_payload),
            JsonSerializer.Deserialize<JsonElement>(o.resource_snapshot), await db.Policies.AsNoTracking().ToListAsync());
        if (d.Code != o.decision || d.Rule?.policy_id != o.policy_id || d.Rule?.version != o.policy_version) throw new Fault(409, "POLICY_CHANGED");
        if (t != null && approved)
        {
            await VerifyReview(o, t);
            var senior = TwoLevels(o);
            if (t.approver_id == o.requested_by_user_id || !Canon.Same(DecisionMac(o, t), t.decision_mac ?? "") ||
                !await db.People.AnyAsync(p => p.user_id == t.approver_id && p.active && p.branch == o.branch && p.version == t.approver_version && p.permissions.Contains("approvals.decide") && (!senior || (p.role == "FinanceLead" && p.permissions.Contains("approvals.final")))))
                throw new Fault(409, "APPROVAL_INVALID");
        }
    }
    public async Task<bool> Dispatch()
    {
        Job j; Operation o; Ticket? t;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var candidate = await db.Jobs.FromSqlRaw("""
              SELECT * FROM execution_results WHERE
              (status in ('READY','RECONCILING') AND next_attempt_at<=clock_timestamp()) OR
              (status='RUNNING' AND lease_until<=clock_timestamp())
              ORDER BY next_attempt_at LIMIT 1 FOR UPDATE SKIP LOCKED
              """).ToListAsync();
            if (candidate.Count == 0) return false;
            j = candidate.Single();
            o = await db.Ops.SingleAsync(x => x.operation_id == j.operation_id);
            t = await db.Tickets.SingleOrDefaultAsync(x => x.operation_id == o.operation_id);
            var now = await db.Now();
            if (t != null && t.status == "APPROVED") { t.status = "EXECUTING"; t.started_at = now; }
            j.status = "RUNNING"; j.lease_owner = Guid.NewGuid(); j.lease_until = now.AddSeconds(20); j.fence++;
            await db.Audit(o.trace_id, "EXECUTION_CLAIMED", new { o.operation_id, j.fence });
            await tx.CommitAsync();
        }
        string? error = null;
        int? http = null;
        bool retry = false;
        JsonElement? result = null;
        try
        {
            if (j.ticket_id != t?.ticket_id || j.downstream_key != (t?.ticket_id ?? o.operation_id) || t != null && t.status != "EXECUTING") throw new Fault(409, "INVALID_JOB");
            if (j.dispatched_at != null && o.tool_name != "orders.read")
            {
                var (code, receipt) = await orders.Send(o.resource_id, o.branch, o.department, o.trace_id, o, j, t, true);
                if (code != 200) throw new HttpRequestException();
                if (receipt.GetProperty("found").GetBoolean()) { result = receipt.GetProperty("result"); http = 200; }
                else if (await db.Now() >= j.send_deadline) error = "NOT_APPLIED";
            }
            if (result == null && error == null)
            {
                await using (var tx = await db.Database.BeginTransactionAsync())
                {
                    await db.Lock("policies");
                    await Check(o, t, true);
                    if (await db.Now() >= j.send_deadline) throw new Fault(409, "SEND_WINDOW_EXPIRED");
                    if (j.attempt_count >= 3) throw new Fault(409, "RETRY_LIMIT");
                    j.dispatched_at = await db.Now(); j.attempt_count++;
                    await db.Audit(o.trace_id, "DISPATCH_INTENT", new { o.operation_id, j.downstream_key, j.attempt_count });
                    await tx.CommitAsync();
                }
                var (status, body) = await orders.Send(o.resource_id, o.branch, o.department, o.trace_id, o, j, t);
                http = status;
                if (status == 200) result = body;
                else if (status >= 500 || status == 401) throw new HttpRequestException();
                else error = status == 412 ? "RESOURCE_CHANGED" : body.TryGetProperty("code", out var ec) ? ec.GetString() : "DOWNSTREAM_REJECTED";
            }
        }
        catch (Fault e)
        {
            error = e.Code; retry = j.dispatched_at != null && o.tool_name != "orders.read";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            error = "RESPONSE_TIMEOUT"; retry = true;
        }
        db.ChangeTracker.Clear();
        await using var finish = await db.Database.BeginTransactionAsync();
        var job = await db.Jobs.SingleAsync(x => x.execution_id == j.execution_id);
        if (job.fence != j.fence || job.lease_owner != j.lease_owner) return true;
        var end = await db.Now();
        job.lease_owner = null; job.lease_until = null; job.downstream_status = http; job.error_code = error;
        job.status = retry ? "RECONCILING" : result != null ? "SUCCEEDED" : "FAILED";
        job.next_attempt_at = end.AddSeconds(job.fence switch { 1 => 1, 2 => 5, 3 => 20, _ => 60 });
        if (!retry)
        {
            job.finished_at = end;
            if (result != null)
            {
                job.response_body = Canon.Write(result.Value); job.response_hash = Canon.Hash(job.response_body);
                if (o.tool_name != "orders.read") job.receipt_id = job.downstream_key;
            }
            if (t != null)
            {
                var ticket = await db.Tickets.SingleAsync(x => x.ticket_id == t.ticket_id);
                ticket.finished_at = end; ticket.failure_code = error; ticket.status = result != null ? "EXECUTED" : "FAILED";
            }
        }
        await db.Audit(o.trace_id, "DOWNSTREAM_RESPONSE", new { o.operation_id, http, error, job.receipt_id, job.response_hash });
        await db.Audit(o.trace_id, retry ? "RECONCILING" : result != null ? "EXECUTED" : "FAILED", new { o.operation_id, job.downstream_key, error });
        await finish.CommitAsync();
        return true;
    }
}
