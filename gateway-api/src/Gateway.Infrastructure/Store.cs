using Microsoft.EntityFrameworkCore;
using Gateway.Domain;
using Gateway.Application;
using StackExchange.Redis;
using System.Text.Json;
namespace Gateway.Infrastructure;

public sealed partial class Store(DbContextOptions<Store> options, IConnectionMultiplexer cache) : DbContext(options), ITraceStore
{
    public static string Env(string key) => Environment.GetEnvironmentVariable(key) ?? throw new Exception("Missing " + key);
    public IDatabase Redis => cache.GetDatabase();
    public DbSet<Person> People => Set<Person>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<Run> Runs => Set<Run>();
    public DbSet<Entry> Logs => Set<Entry>();
    partial void Features(ModelBuilder m);
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Entry>().Property(e => e.seq).ValueGeneratedNever();
        m.Entity<Entry>().HasIndex(e => e.event_id).IsUnique();
        m.Entity<Entry>().HasIndex(e => new { e.trace_id, e.seq });
        m.Entity<Entry>().HasOne<Run>().WithMany().HasForeignKey(e => e.trace_id);
        m.Entity<Run>().HasIndex(e => new { e.agent_id, e.created_at });
        m.Entity<Account>().HasOne<Person>().WithOne().HasForeignKey<Account>(x => x.user_id);
        Features(m);
    }
    public override Task<int> SaveChangesAsync(CancellationToken token = default)
    {
        foreach (var e in ChangeTracker.Entries<Versioned>().Where(e => e.State == EntityState.Modified)) e.Entity.version++;
        return base.SaveChangesAsync(token);
    }
    public Task<DateTime> Now() => Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync();
    public Task Lock(string key) => Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key},0))");
    public static string Envelope(Entry e) => Canon.Json(new
    {
        schema_version = 1,
        seq = e.seq.ToString(),
        e.event_id,
        e.trace_id,
        e.actor_id,
        e.actor_type,
        e.event_type,
        occurred_at = e.occurred_at.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'"),
        event_data = JsonSerializer.Deserialize<JsonElement>(e.event_data)
    });
    public async Task Audit(Guid trace, string type, object data, Actor? who = null)
    {
        if (Database.CurrentTransaction == null) throw new InvalidOperationException("audit requires transaction");
        await SaveChangesAsync();
        await Lock("ledger");
        var prev = await Logs.AsNoTracking().OrderByDescending(x => x.seq).FirstOrDefaultAsync();
        var e = new Entry
        {
            trace_id = trace,
            seq = (prev?.seq ?? 0) + 1,
            prev_hash = prev?.entry_hash ?? new string('0', 64),
            actor_type = who == null ? "WORKER" : who.Agent == null ? "USER" : "AGENT",
            actor_id = who?.Agent?.agent_id ?? who?.User.user_id.ToString() ?? "gateway",
            event_type = type,
            event_data = Canon.Json(data),
            occurred_at = await Now()
        };
        e.canonical_event_json = Envelope(e);
        e.entry_hash = Canon.Link(e.prev_hash, e.canonical_event_json);
        Logs.Add(e);
        await SaveChangesAsync();
    }
    public async Task<Reply> Create(Actor who)
    {
        await using var tx = await Database.BeginTransactionAsync();
        var a = who.Agent!.agent_id;
        await Lock("agent:" + a);
        var now = await Now();
        int count = await Runs.CountAsync(t => t.agent_id == a && t.created_at >= now.Date);
        if (count >= 100) throw new Fault(429, "RUN_LIMIT");
        await Redis.StringSetAsync($"agg:{{{a}}}:runs:{now:yyyyMMdd}", count + 1, now.Date.AddHours(25) - now);
        var run = new Run { agent_id = a, user_id = who.User.user_id, created_at = now, expires_at = now.AddMinutes(30) };
        Runs.Add(run);
        await Audit(run.trace_id, "TRACE_OPENED", new { run.user_id }, who);
        await tx.CommitAsync();
        return new(201, new { run.trace_id, run.expires_at });
    }
    partial void SeedTools();
    public async Task Init()
    {
        await using var tx = await Database.BeginTransactionAsync();
        await Lock("bootstrap");
        var schema = Database.GenerateCreateScript().Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ")
            .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ").Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ");
        await Database.ExecuteSqlRawAsync(schema);
        if (!await People.AnyAsync())
        {
            var users = JsonSerializer.Deserialize<Person[]>(File.ReadAllText(Env("USERS_FILE")))!;
            People.AddRange(users);
            foreach (var (id, key) in new[] { ("billing-agent", "AGENT_KEY"), ("reader-agent", "READ_KEY") })
                Agents.Add(new Agent
                {
                    agent_id = id,
                    key_hash = Canon.Mac(Env("PEPPER"), Env(key)),
                    tools = id == "billing-agent" ? ["orders.read", "orders.note", "orders.refund"] : ["orders.read"]
                });
        }
        if (!await Agents.AnyAsync(x => x.agent_id == "playground"))
            Agents.Add(new Agent { agent_id = "playground", key_hash = "console-only", tools = ["orders.read", "orders.note", "orders.refund"] });
        SeedTools();
        await SaveChangesAsync();
        await Database.ExecuteSqlRawAsync("""
        ALTER TABLE approval_tickets ADD COLUMN IF NOT EXISTS reviewer_id uuid,
            ADD COLUMN IF NOT EXISTS reviewer_version bigint,
            ADD COLUMN IF NOT EXISTS review_reason text,
            ADD COLUMN IF NOT EXISTS review_mac text;
        CREATE TABLE IF NOT EXISTS ledger_heads(singleton boolean primary key check(singleton),seq bigint not null,hash text not null);
        INSERT INTO ledger_heads VALUES(true,0,repeat('0',64)) ON CONFLICT DO NOTHING;
        CREATE OR REPLACE FUNCTION append_head() RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
        BEGIN
          UPDATE public.ledger_heads SET seq=NEW.seq,hash=NEW.entry_hash WHERE seq=NEW.seq-1 AND hash=NEW.prev_hash;
          IF NOT FOUND THEN RAISE EXCEPTION 'Invalid predecessor'; END IF;
          RETURN NEW;
        END $$;
        CREATE OR REPLACE TRIGGER update_ledger AFTER INSERT ON audit_logs FOR EACH ROW EXECUTE FUNCTION append_head();
        GRANT USAGE ON SCHEMA public TO gateway;
        GRANT SELECT,INSERT ON ALL TABLES IN SCHEMA public TO gateway;
        GRANT INSERT,UPDATE ON agents,principals,accounts TO gateway;
        GRANT UPDATE ON policies,tool_registry,approval_tickets,execution_results TO gateway;
        REVOKE INSERT ON tool_registry,ledger_heads FROM gateway;
        GRANT UPDATE ON llm_usage_logs TO gateway;
        CREATE OR REPLACE FUNCTION ticket_guard() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
          IF NEW.frozen_payload<>OLD.frozen_payload OR NEW.payload_hash<>OLD.payload_hash OR NEW.operation_id<>OLD.operation_id
            OR NEW.expires_at<>OLD.expires_at OR NEW.requested_by_user_id<>OLD.requested_by_user_id
            OR (OLD.reviewer_id IS NOT NULL AND (NEW.reviewer_id IS DISTINCT FROM OLD.reviewer_id OR NEW.review_mac IS DISTINCT FROM OLD.review_mac))
            OR NOT ((OLD.status='PENDING' AND NEW.status='PENDING' AND OLD.reviewer_id IS NULL AND NEW.reviewer_id IS NOT NULL AND NEW.reviewer_id<>NEW.requested_by_user_id)
              OR (OLD.status='PENDING' AND NEW.status IN ('APPROVED','REJECTED','EXPIRED'))
              OR (OLD.status='APPROVED' AND NEW.status='EXECUTING')
              OR (OLD.status='EXECUTING' AND NEW.status IN ('EXECUTED','FAILED'))) THEN
            RAISE EXCEPTION 'Illegal ticket change';
          END IF;
          IF OLD.status='PENDING' AND NEW.status<>'EXPIRED' AND (clock_timestamp()>=NEW.expires_at OR (NEW.status<>'PENDING' AND NEW.approver_id IS NULL)) THEN
            RAISE EXCEPTION 'Expired' USING ERRCODE='P1001';
          END IF;
          RETURN NEW;
        END $$;
        CREATE OR REPLACE TRIGGER guard_transition BEFORE UPDATE ON approval_tickets FOR EACH ROW EXECUTE FUNCTION ticket_guard();
        """);
        await tx.CommitAsync();
    }
}
