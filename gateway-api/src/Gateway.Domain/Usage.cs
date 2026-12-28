using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace Gateway.Domain;
[Table("llm_usage_logs")]
public class Usage : Versioned
{
    [Key] public Guid usage_id { get; set; } = Guid.NewGuid();
    public Guid trace_id { get; set; }
    public string agent_id { get; set; } = "";
    public Guid user_id { get; set; }
    public Guid idempotency_key { get; set; }
    public string request_hash { get; set; } = "";
    public string task_tier { get; set; } = "";
    public string provider { get; set; } = "";
    public string model { get; set; } = "";
    public string price_version { get; set; } = "lab-1";
    public long input_rate { get; set; }
    public long output_rate { get; set; }
    public int input_bound { get; set; }
    public int output_limit { get; set; }
    public DateOnly budget_day { get; set; }
    public long reserved_micros { get; set; }
    public long? actual_micros { get; set; }
    public int? input_tokens { get; set; }
    public int? output_tokens { get; set; }
    public string status { get; set; } = "";
    public string? provider_request_id { get; set; }
    public string? response_ciphertext { get; set; }
    public DateTime? purge_at { get; set; }
    public string? error_code { get; set; }
    public DateTime created_at { get; set; }
    public DateTime? sent_at { get; set; }
    public DateTime? settled_at { get; set; }
}
public static class Cost
{
    public static long Total(Usage u, int input, int output) => checked((input * u.input_rate + 999) / 1000 + (output * u.output_rate + 999) / 1000);
    public static long Held(Usage u) => u.status switch { "SETTLED" => u.actual_micros!.Value, "BLOCKED" or "RELEASED" => 0, _ => u.reserved_micros };
}
