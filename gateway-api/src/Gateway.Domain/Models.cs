using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace Gateway.Domain;
public class Fault(int status, string code) : Exception(code)
{
    public int Status => status;
    public string Code => Message;
}
public abstract class Versioned
{
    [ConcurrencyCheck] public long version { get; set; } = 1;
}
[Table("principals")]
public class Person : Versioned
{
    [Key] public Guid user_id { get; set; }
    public string role { get; set; } = "";
    public string branch { get; set; } = "HCM";
    public string department { get; set; } = "Sales";
    public string[] permissions { get; set; } = [];
    public bool active { get; set; } = true;
}
[Table("agents")]
public class Agent : Versioned
{
    [Key] public string agent_id { get; set; } = "";
    public string key_hash { get; set; } = "";
    public bool active { get; set; } = true;
    public bool can_chat { get; set; } = true;
    public decimal daily_budget_usd { get; set; } = 5;
    public decimal max_cost_per_trace { get; set; } = 0.1m;
    public int loop_limit { get; set; } = 3;
    public string[] tools { get; set; } = [];
}
[Table("traces")]
public class Run
{
    [Key] public Guid trace_id { get; set; } = Guid.NewGuid();
    public string? agent_id { get; set; }
    public Guid? user_id { get; set; }
    public string kind { get; set; } = "RUN";
    public DateTime created_at { get; set; } = DateTime.UtcNow;
    public DateTime expires_at { get; set; } = DateTime.UtcNow.AddMinutes(30);
}
[Table("audit_logs")]
public class Entry
{
    [Key] public long seq { get; set; }
    public Guid event_id { get; set; } = Guid.NewGuid();
    public Guid trace_id { get; set; }
    public string event_type { get; set; } = "";
    public string actor_id { get; set; } = "";
    public string actor_type { get; set; } = "";
    public DateTime occurred_at { get; set; }
    public string event_data { get; set; } = "";
    public string canonical_event_json { get; set; } = "";
    public string prev_hash { get; set; } = "";
    public string entry_hash { get; set; } = "";
}
public record Actor(Person User, Agent? Agent, DateTime Expires, bool Mfa)
{
    public void Need(string scope)
    {
        if (!User.permissions.Contains(scope)) throw new Fault(403, "SCOPE_DENIED");
    }
}
public record Reply(int Status, object Body, string? Location = null, long? Version = null);
