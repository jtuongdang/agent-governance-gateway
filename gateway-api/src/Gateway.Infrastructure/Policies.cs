using Gateway.Domain;
using Gateway.Application;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
namespace Gateway.Infrastructure;

public sealed partial class Store
{
    public DbSet<Tool> Tools => Set<Tool>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<Operation> Ops => Set<Operation>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Job> Jobs => Set<Job>();
    partial void UsageModel(ModelBuilder m);
    partial void Features(ModelBuilder m)
    {
        m.Entity<Policy>().HasIndex(x => new { x.tool_name, x.priority }).IsUnique().HasFilter("enabled AND NOT deleted");
        m.Entity<Policy>().HasOne<Tool>().WithMany().HasForeignKey(x => x.tool_name);
        m.Entity<Operation>().HasIndex(x => x.idempotency_key).IsUnique();
        m.Entity<Operation>().HasIndex(x => new { x.trace_id, x.tool_name, x.payload_hash });
        m.Entity<Operation>().HasOne<Run>().WithMany().HasForeignKey(x => x.trace_id);
        m.Entity<Operation>().HasOne<Policy>().WithMany().HasForeignKey(x => x.policy_id);
        m.Entity<Operation>().HasOne<Tool>().WithMany().HasForeignKey(x => x.tool_name);
        m.Entity<Ticket>().HasIndex(x => x.operation_id).IsUnique();
        m.Entity<Ticket>().HasIndex(x => x.idempotency_key).IsUnique();
        m.Entity<Ticket>().HasIndex(x => new { x.branch, x.status, x.expires_at });
        m.Entity<Ticket>().HasOne<Operation>().WithMany().HasForeignKey(x => x.operation_id);
        m.Entity<Ticket>().ToTable(t => t.HasCheckConstraint("independent", "approver_id IS NULL OR approver_id <> requested_by_user_id"));
        m.Entity<Job>().HasIndex(x => x.operation_id).IsUnique();
        m.Entity<Job>().HasIndex(x => x.downstream_key).IsUnique();
        m.Entity<Job>().HasIndex(x => new { x.status, x.next_attempt_at });
        m.Entity<Job>().HasOne<Operation>().WithMany().HasForeignKey(x => x.operation_id);
        m.Entity<Job>().HasOne<Ticket>().WithMany().HasForeignKey(x => x.ticket_id);
        UsageModel(m);
    }
    partial void SeedTools()
    {
        if (Tools.Any()) return;
        foreach (string action in new[] { "read", "note", "refund" })
            Tools.Add(new Tool
            {
                tool_name = "orders." + action,
                method = action == "read" ? "GET" : "POST",
                route_template = "/internal/orders/{id}" + (action == "read" ? "" : action == "note" ? "/notes" : "/refund")
            });
        void Seed(string id, string tool, int priority, string tier, object predicate) =>
            Policies.Add(new Policy
            {
                policy_id = "p-" + id,
                name = id,
                enabled = true,
                priority = priority,
                tool_name = "orders." + tool,
                risk_tier = tier,
                decision = tier == "HIGH_RISK" ? "REQUIRE_APPROVAL" : "ALLOW",
                predicate = Canon.Json(predicate)
            });
        Seed("read", "read", 100, "READ_ONLY", new { field = "resource.branch", op = "in", value = new[] { "HCM", "HN" } });
        Seed("note", "note", 100, "LOW_MUTATION", new { field = "resource.status", op = "in", value = new[] { "PAID", "PARTIALLY_REFUNDED", "REFUNDED" } });
        Seed("review", "refund", 300, "HIGH_RISK", new { field = "resource.projected_refund", op = "gt", value = 500000 });
        Seed("small", "refund", 100, "LOW_MUTATION", new
        {
            all = new object[]{
            new {field="resource.projected_refund",op="lte",value=500000},new{field="user.role",op="in",value=new[]{"Manager","Admin"}}}
        });
    }
    public static void CheckVersion(Call c, long version)
    {
        if (c.Version == null) throw new Fault(428, "VERSION_REQUIRED");
        if (c.Version != version) throw new Fault(412, "STALE_VERSION");
    }
    static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    static Policy ParseRule(Policy row, JsonElement j)
    {
        j.Fields("policy_id", "tool_name", "priority", "enabled", "predicate", "name", "decision", "risk_tier", "change_reason");
        if (!Regex.IsMatch(row.policy_id, "^[a-z][a-z0-9-]{0,63}$") || j.Str("policy_id") != row.policy_id || j.Str("tool_name") != row.tool_name) throw new Fault(400, "INVALID_ID");
        row.name = j.Str("name", 120);
        row.decision = j.Str("decision"); row.risk_tier = j.Str("risk_tier");
        if (row.risk_tier != (row.decision switch
        {
            "ALLOW" => row.tool_name == "orders.read" ? "READ_ONLY" : "LOW_MUTATION",
            "DENY" => "FORBIDDEN",
            "REQUIRE_APPROVAL" => "HIGH_RISK",
            _ => throw new Fault(400, "INVALID_DECISION")
        }))
            throw new Fault(400, "INVALID_TIER");
        if (j.GetProperty("priority").ValueKind != JsonValueKind.Number || !j.GetProperty("priority").TryGetInt32(out int priority) || priority is < 0 or > 100000) throw new Fault(400, "INVALID_PRIORITY");
        row.priority = priority;
        row.enabled = j.GetProperty("enabled").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new Fault(400, "INVALID_ENABLED") };
        var pred = j.GetProperty("predicate");
        Risk.Match(pred, row.tool_name);
        row.predicate = Canon.Write(pred);
        return row;
    }
    public async Task<Reply> Simulate(Call c)
    {
        c.Who.Need("policies.read");
        var j = c.Body;
        j.Fields("policy", "user_role", "branch", "agent_id", "order", "args");
        var draft = j.GetProperty("policy");
        var tool = draft.Str("tool_name");
        var args = j.GetProperty("args");
        Risk.Validate(tool, args);
        var order = j.GetProperty("order");
        order.Fields("branch", "department", "paid_amount", "refunded_amount", "status");
        if (order.GetProperty("refunded_amount").ValueKind != JsonValueKind.Number || !order.GetProperty("refunded_amount").TryGetInt64(out long refunded) || refunded < 0 || refunded > order.Num("paid_amount"))
            throw new Fault(400, "INVALID_BALANCE");
        var role = j.Str("user_role");
        var p = JsonSerializer.Deserialize<Person[]>(File.ReadAllText(Env("USERS_FILE")))!.SingleOrDefault(x => x.role == role) ?? throw new Fault(400, "INVALID_ROLE");
        p.branch = j.Str("branch");
        var aid = j.Str("agent_id");
        var agent = await Agents.AsNoTracking().SingleOrDefaultAsync(x => x.agent_id == aid && x.active) ?? throw new Fault(400, "INVALID_AGENT");
        if (!p.permissions.Contains(tool) || !agent.tools.Contains(tool) || !await Tools.AnyAsync(x => x.tool_name == tool && x.enabled))
            return new(200, new { decision = "DENY", reason = "SCOPE_DENIED" });
        var rule = ParseRule(new Policy { policy_id = draft.Str("policy_id"), tool_name = tool }, draft);
        var policies = await Policies.AsNoTracking().Where(x => x.tool_name == tool && !x.deleted && x.policy_id != rule.policy_id).ToListAsync();
        if (rule.enabled && policies.Any(x => x.enabled && x.priority == rule.priority)) throw new Fault(409, "DUPLICATE_PRIORITY");
        policies.Add(rule);
        var d = Risk.Evaluate(new Actor(p, agent, DateTime.UtcNow.AddMinutes(1), false), tool, args, order, policies);
        return new(200, new
        {
            decision = d.Code,
            reason = d.Reason,
            policy = d.Rule?.policy_id,
            risk = d.Risk,
            levels = d.Code != "REQUIRE_APPROVAL" ? 0 : tool == "orders.refund" && refunded + args.Num("amount") > 1000000 ? 2 : 1
        });
    }
    public async Task<Reply> PolicyRequest(Call c, string method, string? id, string? filter)
    {
        c.Who.Need(method == "GET" ? "policies.read" : "policies.write");
        object View(Policy p) => new { p.policy_id, p.name, p.enabled, p.tool_name, p.priority, p.risk_tier, p.decision, p.version, p.updated_at, p.updated_by, predicate = Parse(p.predicate), policy_epoch = Tools.Local.First(t => t.tool_name == p.tool_name).policy_epoch };
        if (method == "GET")
        {
            await Tools.LoadAsync();
            var q = Policies.Where(p => !p.deleted);
            if (id == null) return new(200, new { items = (await q.Where(x => filter == null || x.tool_name == filter).OrderByDescending(x => x.priority).ToListAsync()).Select(View).ToArray(), next_cursor = (string?)null });
            var item = await q.SingleOrDefaultAsync(p => p.policy_id == id) ?? throw new Fault(404, "NOT_FOUND");
            return new(200, View(item), Version: item.version);
        }
        if (!c.Who.Mfa) throw new Fault(403, "MFA_REQUIRED");
        if ((method == "POST") != (id == null)) throw new Fault(400, "INVALID_ROUTE");
        await using var tx = await Database.BeginTransactionAsync();
        await Lock("policies");
        var j = c.Body;
        var row = method == "POST" ? new Policy { policy_id = j.Str("policy_id", 64), tool_name = j.Str("tool_name") } :
            await Policies.SingleOrDefaultAsync(p => p.policy_id == id && !p.deleted) ?? throw new Fault(404, "NOT_FOUND");
        var tool = await Tools.SingleOrDefaultAsync(t => t.tool_name == row.tool_name) ?? throw new Fault(400, "UNKNOWN_TOOL");
        if (method != "POST") CheckVersion(c, row.version);
        if (method == "POST" && await Policies.AnyAsync(x => x.policy_id == row.policy_id)) throw new Fault(409, "DUPLICATE");
        var before = method == "POST" ? null : View(row);
        if (method == "DELETE")
        {
            row.enabled = false; row.deleted = true;
        }
        else
        {
            ParseRule(row, j);
        }
        row.updated_by = c.Who.User.user_id; row.updated_at = await Now();
        if (method == "POST") Policies.Add(row);
        tool.policy_epoch++;
        Runs.Add(new Run { trace_id = c.Trace, kind = "OPS", user_id = row.updated_by });
        await SaveChangesAsync();
        await Audit(c.Trace, "POLICY_CHANGED", new { before, after = View(row), reason = j.Str("change_reason", 200), method }, c.Who);
        await tx.CommitAsync();
        return new(method == "DELETE" ? 204 : method == "POST" ? 201 : 200, View(row), "/v1/policies/" + row.policy_id, row.version);
    }
}
