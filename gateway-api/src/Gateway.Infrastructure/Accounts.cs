using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Gateway.Domain;

namespace Gateway.Infrastructure;

[Table("accounts")]
[Index(nameof(user_id), IsUnique = true)]
[Index(nameof(federated), IsUnique = true)]
public class Account
{
    [Key] public string login { get; set; } = "";
    public Guid user_id { get; set; }
    public string? password_hash { get; set; }
    public string? protected_seed { get; set; }
    public string? federated { get; set; }
}

public sealed partial class Store
{
    public DbSet<Account> Accounts => Set<Account>();
    public async Task Record(Actor actor, string action, object data)
    {
        var run = new Run { kind = "SYSTEM", user_id = actor.User.user_id };
        Runs.Add(run);
        await Audit(run.trace_id, action, data, actor);
    }
}
