using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Gateway.Domain;

[Table("tool_registry")]
public class Tool : Versioned
{
    [Key] public string tool_name { get; set; } = "";
    public string method { get; set; } = "";
    public string route_template { get; set; } = "";
    public bool enabled { get; set; } = true;
    public long policy_epoch { get; set; } = 1;
}
[Table("policies")]
public class Policy : Versioned
{
    [Key] public string policy_id { get; set; } = "";
    public string name { get; set; } = "";
    public string tool_name { get; set; } = "";
    public int priority { get; set; }
    public string predicate { get; set; } = "";
    public string decision { get; set; } = "";
    public string risk_tier { get; set; } = "";
    public bool enabled { get; set; }
    public bool deleted { get; set; }
    public DateTime updated_at { get; set; } = DateTime.UtcNow;
    public Guid updated_by { get; set; }
}
[Table("operations")]
public class Operation
{
    [Key] public Guid operation_id { get; set; } = Guid.NewGuid();
    public Guid trace_id { get; set; }
    public Guid requested_by_user_id { get; set; }
    public string agent_id { get; set; } = "";
    public string tool_name { get; set; } = "";
    public string branch { get; set; } = "";
    public string department { get; set; } = "";
    public Guid idempotency_key { get; set; }
    public string request_hash { get; set; } = "";
    public string frozen_payload { get; set; } = "";
    public string payload_hash { get; set; } = "";
    public string ai_rationale { get; set; } = "";
    public long user_version { get; set; }
    public long agent_version { get; set; }
    public string? policy_id { get; set; }
    public long? policy_version { get; set; }
    public long policy_epoch { get; set; }
    public long tool_version { get; set; }
    public string decision { get; set; } = "";
    public string risk_tier { get; set; } = "";
    public string reason_code { get; set; } = "";
    public string resource_id { get; set; } = "";
    public long resource_version { get; set; }
    public string resource_snapshot { get; set; } = "";
    public DateTime delegation_expires_at { get; set; }
    public DateTime created_at { get; set; }
    public string envelope_mac { get; set; } = "";
}
[Table("approval_tickets")]
public class Ticket : Versioned
{
    [Key] public Guid ticket_id { get; set; } = Guid.NewGuid();
    public Guid operation_id { get; set; }
    public Guid trace_id { get; set; }
    public string branch { get; set; } = "";
    public Guid requested_by_user_id { get; set; }
    public Guid idempotency_key { get; set; }
    public string frozen_payload { get; set; } = "";
    public string payload_hash { get; set; } = "";
    public string ai_rationale { get; set; } = "";
    public string status { get; set; } = "PENDING";
    public DateTime created_at { get; set; }
    public DateTime expires_at { get; set; }
    public DateTime? decided_at { get; set; }
    public Guid? reviewer_id { get; set; }
    public long? reviewer_version { get; set; }
    public string? review_reason { get; set; }
    public string? review_mac { get; set; }
    public Guid? approver_id { get; set; }
    public long? approver_version { get; set; }
    public string? decision_reason { get; set; }
    public string? decision_mac { get; set; }
    public DateTime? started_at { get; set; }
    public DateTime? finished_at { get; set; }
    public string? failure_code { get; set; }
}
[Table("execution_results")]
public class Job : Versioned
{
    [Key] public Guid execution_id { get; set; } = Guid.NewGuid();
    public Guid operation_id { get; set; }
    public Guid? ticket_id { get; set; }
    public Guid downstream_key { get; set; }
    public string status { get; set; } = "READY";
    public int attempt_count { get; set; }
    public DateTime next_attempt_at { get; set; }
    public DateTime? lease_until { get; set; }
    public Guid? lease_owner { get; set; }
    public long fence { get; set; }
    public DateTime send_deadline { get; set; }
    public DateTime? dispatched_at { get; set; }
    public int? downstream_status { get; set; }
    public Guid? receipt_id { get; set; }
    public string? response_body { get; set; }
    public string? response_hash { get; set; }
    public string? error_code { get; set; }
    public DateTime? finished_at { get; set; }
}

public record Decision(string Code, string Risk, Policy? Rule, string Reason);
public static class Risk
{
    public static string Validate(string tool, JsonElement a)
    {
        switch (tool)
        {
            case "orders.read": a.Fields("order_id"); break;
            case "orders.note": a.Fields("order_id", "text"); a.Str("text", 500); break;
            case "orders.refund":
                a.Fields("order_id", "case_id", "amount", "currency", "reason_code");
                a.Num("amount");
                if (a.Str("currency") != "VND" || !Guid.TryParseExact(a.Str("case_id"), "D", out _) ||
                    a.Str("reason_code") is not ("RETURN" or "DUPLICATE" or "SERVICE_FAILURE")) throw new Fault(400, "INVALID_REFUND");
                break;
            default: throw new Fault(403, "UNKNOWN_TOOL");
        }
        var id = a.Str("order_id");
        if (!Regex.IsMatch(id, @"^ORD-[0-9]{1,20}\z")) throw new Fault(400, "INVALID_ORDER");
        return id;
    }
    public static bool Match(JsonElement root, string tool, Dictionary<string, object>? facts = null)
    {
        int count = 0;
        bool Visit(JsonElement n, int depth)
        {
            var bad = new Fault(400, "INVALID_PREDICATE");
            if (++count > 64 || depth > 8 || n.ValueKind != JsonValueKind.Object) throw bad;
            foreach (string k in new[] { "all", "any" })
                if (n.TryGetProperty(k, out var children))
                {
                    n.Fields(k);
                    if (children.ValueKind != JsonValueKind.Array || children.GetArrayLength() is < 1 or > 16) throw bad;
                    bool result = k == "all";
                    foreach (var child in children.EnumerateArray()) result = k == "all" ? result & Visit(child, depth + 1) : result | Visit(child, depth + 1);
                    return result;
                }
            n.Fields("field", "op", "value");
            var field = n.Str("field"); var op = n.Str("op"); var val = n.GetProperty("value");
            var money = field is "args.amount" or "resource.projected_refund";
            if (field is not ("user.role" or "user.branch" or "user.department" or "agent.id" or "tool.name" or "resource.branch" or "resource.status")
                && !(tool == "orders.refund" && (money || field == "args.currency"))) throw bad;
            bool Compare(JsonElement v)
            {
                if (money)
                {
                    if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out var num)) throw bad;
                    long x = (long)(facts?[field] ?? 0L);
                    return op switch { "gt" => x > num, "gte" => x >= num, "lt" => x < num, "lte" => x <= num, "eq" or "in" => x == num, _ => throw bad };
                }
                if (v.ValueKind != JsonValueKind.String || op is not ("eq" or "in")) throw bad;
                return (string?)facts?[field] == v.GetString();
            }
            if (op != "in") return Compare(val);
            if (val.ValueKind != JsonValueKind.Array || val.GetArrayLength() is < 1 or > 32) throw bad;
            return val.EnumerateArray().Select(Compare).ToArray().Any(x => x);
        }
        return Visit(root, 1);
    }
    public static Decision Evaluate(Actor actor, string tool, JsonElement args, JsonElement order, IEnumerable<Policy> rules)
    {
        var u = actor.User;
        Decision Deny(string reason) => new("DENY", "FORBIDDEN", null, reason);
        if (order.Str("branch") != u.branch || order.Str("department") != u.department) return Deny("ABAC_DENIED");
        long amount = tool == "orders.refund" ? args.Num("amount") : 0;
        long refunded = order.GetProperty("refunded_amount").GetInt64();
        if (amount > order.Num("paid_amount") - refunded) return Deny("INSUFFICIENT_BALANCE");
        var facts = new Dictionary<string, object>
        {
            ["user.role"] = u.role,
            ["user.branch"] = u.branch,
            ["user.department"] = u.department,
            ["agent.id"] = actor.Agent!.agent_id,
            ["tool.name"] = tool,
            ["resource.branch"] = order.Str("branch"),
            ["resource.status"] = order.Str("status"),
            ["args.amount"] = amount,
            ["args.currency"] = "VND",
            ["resource.projected_refund"] = refunded + amount
        };
        foreach (var rule in rules.Where(x => x.enabled && !x.deleted && x.tool_name == tool).OrderByDescending(x => x.priority).ThenBy(x => x.policy_id))
        {
            if (!Match(JsonSerializer.Deserialize<JsonElement>(rule.predicate), tool, facts)) continue;
            if (rule.decision == "ALLOW" && amount > 0 && refunded + amount > 500000)
                return new("REQUIRE_APPROVAL", "HIGH_RISK", rule, "CUMULATIVE_FLOOR");
            return new(rule.decision, rule.risk_tier, rule, rule.decision == "DENY" ? "POLICY_DENY" : "MATCH");
        }
        return Deny("DEFAULT_DENY");
    }
}
