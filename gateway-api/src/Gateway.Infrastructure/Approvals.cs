using Gateway.Domain;
using Gateway.Application;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using System.Text.Json;
namespace Gateway.Infrastructure;

public sealed partial class Engine
{
    static bool TwoLevels(Operation o) => o.tool_name == "orders.refund" &&
        JsonSerializer.Deserialize<JsonElement>(o.resource_snapshot).GetProperty("refunded_amount").GetInt64()
        + JsonSerializer.Deserialize<JsonElement>(o.frozen_payload).Num("amount") > 1000000;

    static bool Eligible(Ticket t, Operation o, Person u) =>
        t.reviewer_id != u.user_id && (!TwoLevels(o) ||
            (t.reviewer_id == null ? u.role == "FinanceApprover" : u.role == "FinanceLead" && u.permissions.Contains("approvals.final")));

    static string ReviewMac(Operation o, Ticket t) => Sign("review-v1", new { o.envelope_mac, t.ticket_id, t.reviewer_id, t.reviewer_version, t.review_reason });
    async Task VerifyReview(Operation o, Ticket t)
    {
        if (!TwoLevels(o)) return;
        if (t.reviewer_id == null || t.reviewer_id == t.requested_by_user_id || t.reviewer_id == t.approver_id ||
            !Canon.Same(ReviewMac(o, t), t.review_mac ?? "") ||
            !await db.People.AnyAsync(p => p.user_id == t.reviewer_id && p.active && p.role == "FinanceApprover" &&
                p.permissions.Contains("approvals.decide") && p.branch == t.branch && p.version == t.reviewer_version))
            throw new Fault(409, "REVIEW_INVALID");
    }
    static object View(Ticket t, Operation o, Job? j, Actor who, DateTime now, bool detail)
    {
        var args = JsonSerializer.Deserialize<JsonElement>(t.frozen_payload);
        var resource = JsonSerializer.Deserialize<JsonElement>(o.resource_snapshot);
        var amount = args.TryGetProperty("amount", out var a) ? a.GetInt64() : 0;
        var projected = resource.GetProperty("refunded_amount").GetInt64() + amount;
        var user = who.User;
        bool can = t.status == "PENDING" && now < t.expires_at && user.user_id != t.requested_by_user_id && who.Mfa &&
            user.department == "Finance" && user.permissions.Contains("approvals.decide") && Eligible(t, o, user);
        return new
        {
            t.ticket_id,
            t.reviewer_id,
            review_reason = detail ? t.review_reason : null,
            levels = TwoLevels(o) ? 2 : 1,
            stage = t.reviewer_id == null ? 1 : 2,
            t.operation_id,
            t.trace_id,
            t.status,
            t.version,
            t.branch,
            o.agent_id,
            t.requested_by_user_id,
            o.tool_name,
            order_id = o.resource_id,
            amount,
            currency = "VND",
            o.risk_tier,
            o.policy_id,
            o.policy_version,
            t.created_at,
            t.expires_at,
            t.approver_id,
            t.decided_at,
            reconciliation_required = j?.status == "RECONCILING",
            allowed_actions = can ? new[] { "APPROVE", "REJECT" } : Array.Empty<string>(),
            frozen_payload = detail ? (JsonElement?)args : null,
            payload_hash = detail ? t.payload_hash : null,
            ai_rationale = detail ? t.ai_rationale : null,
            decision_reason = detail ? t.decision_reason : null,
            resource = detail ? new
            {
                version = o.resource_version,
                paid_amount = resource.Num("paid_amount"),
                refunded_amount = projected - amount,
                projected_refund = projected,
                remaining_after = resource.Num("paid_amount") - projected
            } : null,
            execution = detail && j != null ? new { j.status, j.downstream_key, j.attempt_count, j.dispatched_at, j.next_attempt_at, j.receipt_id, j.finished_at, j.error_code } : null
        };
    }
    public async Task<Reply> Inbox(Call c, Guid? id, Dictionary<string, string> q)
    {
        c.Who.Need("approvals.read");
        var query = from t in db.Tickets.AsNoTracking()
                    join o in db.Ops on t.operation_id equals o.operation_id
                    join j in db.Jobs on t.operation_id equals j.operation_id into allJobs
                    from job in allJobs.DefaultIfEmpty()
                    where t.branch == c.Who.User.branch
                    select new { t, o, j = job };
        var now = await db.Now();
        if (id != null)
        {
            var row = await query.SingleOrDefaultAsync(x => x.t.ticket_id == id) ?? throw new Fault(404, "NOT_FOUND");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Audit(row.t.trace_id, "TICKET_VIEWED", new { id }, c.Who);
            await tx.CommitAsync();
            return new(200, View(row.t, row.o, row.j, c.Who, now, true), Version: row.t.version);
        }
        var status = q.GetValueOrDefault("status", "PENDING");
        if (status != "ALL") query = query.Where(x => x.t.status == status);
        if (q.TryGetValue("tool_name", out var tool)) query = query.Where(x => x.o.tool_name == tool);
        if (q.TryGetValue("trace_id", out var trace)) query = query.Where(x => x.t.trace_id == Guid.Parse(trace));
        if (q.TryGetValue("agent_id", out var agent)) query = query.Where(x => x.o.agent_id == agent);
        if (q.TryGetValue("branch", out var branch)) query = query.Where(x => x.t.branch == branch);
        var page = new Page(q, c.Who);
        var rows = await query.OrderBy(x => x.t.expires_at).ThenBy(x => x.t.ticket_id).Skip(page.Skip).Take(page.Limit + 1).ToListAsync();
        return new(200, new { items = rows.Take(page.Limit).Select(x => View(x.t, x.o, x.j, c.Who, now, false)), next_cursor = page.Next(rows.Count) });
    }
    public async Task<Reply> Decide(Call c, Guid id, bool approve)
    {
        var u = c.Who.User;
        c.Who.Need("approvals.decide");
        if (!c.Who.Mfa) throw new Fault(403, "MFA_REQUIRED");
        c.Body.Fields("expected_payload_hash", "reason");
        string reason = c.Body.Str("reason", 500);
        var prior = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(x => x.ticket_id == id && x.branch == u.branch) ?? throw new Fault(404, "NOT_FOUND");
        if (prior.requested_by_user_id == u.user_id) throw new Fault(403, "SELF_APPROVAL");
        if (u.department != "Finance") throw new Fault(403, "ABAC_DENIED");
        if (prior.status != "PENDING") throw new Fault(409, prior.status == "EXPIRED" ? "TICKET_EXPIRED" : "ALREADY_DECIDED");
        var o = await db.Ops.AsNoTracking().SingleAsync(x => x.operation_id == prior.operation_id);
        Integrity(o, prior);
        if (!Eligible(prior, o, u)) throw new Fault(403, "WRONG_REVIEW_STAGE");
        long current = o.resource_version;
        if (approve)
        {
            var (http, snapshot) = await orders.Send(o.resource_id, o.branch, o.department, o.trace_id);
            if (http != 200) throw new Fault(409, "RESOURCE_CHANGED");
            current = snapshot.Num("version");
        }
        string key = $"agg:lock:ticket:{{{id}}}", token = Guid.NewGuid().ToString();
        if (!await db.Redis.StringSetAsync(key, token, TimeSpan.FromSeconds(10), When.NotExists)) throw new Fault(409, "TICKET_BUSY");
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout='3s'");
            await db.Lock("policies");
            var t = (await db.Tickets.FromSqlInterpolated($"SELECT * FROM approval_tickets WHERE ticket_id={id} FOR UPDATE").ToListAsync()).Single();
            if (t.status != "PENDING") throw new Fault(409, "ALREADY_DECIDED");
            Store.CheckVersion(c, t.version);
            if (!Eligible(t, o, u)) throw new Fault(403, "WRONG_REVIEW_STAGE");
            Integrity(o, t);
            if (!Canon.Same(c.Body.Str("expected_payload_hash"), t.payload_hash)) throw new Fault(409, "PAYLOAD_INTEGRITY");
            if (!await db.People.AnyAsync(x => x.user_id == u.user_id && x.version == u.version && x.active)) throw new Fault(403, "ACCESS_REVOKED");
            if (approve) await Check(o, t, false);
            if (current != o.resource_version) throw new Fault(409, "RESOURCE_CHANGED");
            var now = await db.Now();
            if (now >= t.expires_at)
            {
                t.status = "EXPIRED"; t.finished_at = now;
                await db.Audit(t.trace_id, t.status, new { t.ticket_id }); await tx.CommitAsync();
                throw new Fault(409, "TICKET_EXPIRED");
            }
            if (approve && TwoLevels(o) && t.reviewer_id == null)
            {
                t.reviewer_id = u.user_id; t.reviewer_version = u.version; t.review_reason = reason; t.review_mac = ReviewMac(o, t);
                await db.Audit(t.trace_id, "LEVEL_ONE_APPROVED", new { t.ticket_id, t.reviewer_id, t.payload_hash }, c.Who);
                await tx.CommitAsync();
                return new(202, new { t.ticket_id, t.status, t.version, stage = 2 }, Version: t.version);
            }
            if (approve) await VerifyReview(o, t);
            t.status = approve ? "APPROVED" : "REJECTED";
            t.approver_id = u.user_id; t.approver_version = u.version; t.decided_at = now; t.decision_reason = reason;
            t.decision_mac = approve ? DecisionMac(o, t) : Sign("reject", new { t.ticket_id, reason, u.user_id });
            if (approve) db.Jobs.Add(Schedule(o, t, now));
            else t.finished_at = now;
            await db.Audit(t.trace_id, t.status, new { t.ticket_id, t.approver_id, t.payload_hash }, c.Who);
            await tx.CommitAsync();
            var url = "/v1/approvals/" + id;
            return new(approve ? 202 : 200, new { t.ticket_id, t.status, t.version, poll_url = url, poll_after_seconds = 2 }, url, t.version);
        }
        finally { await db.Redis.ScriptEvaluateAsync("if redis.call('GET',KEYS[1])==ARGV[1] then return redis.call('DEL',KEYS[1]) end return 0", [key], [token]); }
    }
    public async Task Expire()
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var due = await db.Tickets.FromSqlRaw("SELECT * FROM approval_tickets WHERE status='PENDING' AND expires_at<=clock_timestamp() ORDER BY expires_at LIMIT 100 FOR UPDATE SKIP LOCKED").ToListAsync();
        foreach (var t in due)
        {
            t.status = "EXPIRED"; t.finished_at = await db.Now();
            await db.Audit(t.trace_id, t.status, new { t.ticket_id });
        }
        await tx.CommitAsync();
        db.ChangeTracker.Clear();
    }
}
public class Page
{
    public int Skip { get; }
    public int Limit { get; }
    readonly string scope;
    string Tag(string prefix) => Canon.Mac(Store.Env("MAC_SECRET"), scope + prefix);
    public Page(Dictionary<string, string> q, Actor who)
    {
        Limit = int.Parse(q.GetValueOrDefault("limit", "50"));
        if (Limit is < 1 or > 100) throw new Fault(400, "INVALID_LIMIT");
        scope = who.User.user_id + Canon.Json(q.Where(k => k.Key != "cursor").ToDictionary());
        if (!q.TryGetValue("cursor", out var cursor)) return;
        var p = cursor.Split('.');
        if (p.Length != 3 || !Canon.Same(Tag(p[0] + "." + p[1]), p[2]) || long.Parse(p[1]) < DateTimeOffset.UtcNow.ToUnixTimeSeconds()) throw new Fault(400, "INVALID_CURSOR");
        Skip = int.Parse(p[0]);
    }
    public string? Next(int n)
    {
        if (n <= Limit) return null;
        var prefix = $"{Skip + Limit}.{DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds()}";
        return prefix + "." + Tag(prefix);
    }
}
