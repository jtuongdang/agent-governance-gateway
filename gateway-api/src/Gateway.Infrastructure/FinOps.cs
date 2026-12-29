using Gateway.Domain;
using Gateway.Application;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using StackExchange.Redis;
namespace Gateway.Infrastructure;

public sealed partial class Store
{
    public DbSet<Usage> Usages => Set<Usage>();
    partial void UsageModel(ModelBuilder m)
    {
        m.Entity<Usage>().HasIndex(u => u.idempotency_key).IsUnique();
        m.Entity<Usage>().HasIndex(u => new { u.agent_id, u.budget_day });
        m.Entity<Usage>().HasOne<Run>().WithMany().HasForeignKey(u => u.trace_id);
        m.Entity<Usage>().HasIndex(u => new { u.provider, u.provider_request_id }).IsUnique();
    }
    const string Budget = """
        local day,trace,amount=tonumber(ARGV[1]),tonumber(ARGV[2]),tonumber(ARGV[3])
        if day+amount>tonumber(ARGV[4]) then return 1 end
        if trace+amount>tonumber(ARGV[5]) then return 2 end
        redis.call('SET',KEYS[1],day+amount,'PXAT',ARGV[6])
        redis.call('SET',KEYS[2],trace+amount,'PXAT',ARGV[7])
        redis.call('SET',KEYS[3],ARGV[8],'PXAT',ARGV[6])
        return 0
        """;
    async Task<string?> Reserve(Usage u, Agent agent, Run run, bool settle = false)
    {
        var rows = await Usages.AsNoTracking().Where(x => x.agent_id == u.agent_id && (x.budget_day == u.budget_day || x.trace_id == u.trace_id)
            && x.usage_id != u.usage_id && x.status != "BLOCKED" && x.status != "RELEASED")
            .Select(x => new { x.budget_day, x.trace_id, amount = x.actual_micros ?? x.reserved_micros }).ToListAsync();
        var trace = rows.Where(x => x.trace_id == u.trace_id).ToList();
        if (!settle && trace.Count >= 8) return "TURN_LIMIT";
        var prefix = $"agg:{{{u.agent_id}}}:";
        var date = u.budget_day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var res = (int)await Redis.ScriptEvaluateAsync(Budget,
            [prefix + "usd:day:" + date.ToString("yyyyMMdd"), prefix + "usd:trace:" + u.trace_id, prefix + "hold:" + u.usage_id],
            [rows.Where(x=>x.budget_day==u.budget_day).Sum(x=>x.amount),trace.Sum(x=>x.amount),Cost.Held(u),
             settle?9007199254740991L:(long)(agent.daily_budget_usd*1000000),settle?9007199254740991L:(long)(agent.max_cost_per_trace*1000000),
             new DateTimeOffset(date.AddDays(3)).ToUnixTimeMilliseconds(),new DateTimeOffset(run.expires_at.AddHours(48)).ToUnixTimeMilliseconds(),u.status]);
        return res switch { 1 => "DAILY_BUDGET", 2 => "TRACE_BUDGET", _ => null };
    }
    static byte[] CacheKey() => Convert.FromHexString(Canon.Mac(Env("MAC_SECRET"), "chat-cache-v1"));
    static string Encrypt(Usage u, JsonElement message)
    {
        using var aes = new AesGcm(CacheKey(), 16);
        var plain = Encoding.UTF8.GetBytes(message.GetRawText());
        byte[] nonce = RandomNumberGenerator.GetBytes(12), cipher = new byte[plain.Length], tag = new byte[16];
        aes.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(u.usage_id.ToString() + u.trace_id));
        return Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }
    static JsonElement? ReadMessage(Usage u)
    {
        if (u.response_ciphertext == null || u.purge_at <= DateTime.UtcNow) return null;
        using var aes = new AesGcm(CacheKey(), 16);
        var bytes = Convert.FromBase64String(u.response_ciphertext);
        byte[] plain = new byte[bytes.Length - 28];
        aes.Decrypt(bytes[..12], bytes[28..], bytes[12..28], plain, Encoding.UTF8.GetBytes(u.usage_id.ToString() + u.trace_id));
        return JsonSerializer.Deserialize<JsonElement>(plain);
    }
    static Reply UsageReply(Usage u, bool post)
    {
        if (post && u.status == "BLOCKED") throw new Fault(429, u.error_code!);
        if (post && u.status == "RELEASED") throw new Fault(409, "RELEASED");
        var message = ReadMessage(u);
        if (post && message == null && u.status == "SETTLED") throw new Fault(409, "RESULT_PURGED");
        var url = "/v1/gateway/llm/usage/" + u.usage_id;
        int status = post && u.status != "SETTLED" ? 202 : 200;
        return new(status, new
        {
            u.usage_id,
            u.trace_id,
            u.status,
            u.model,
            message,
            poll_url = url,
            poll_after_seconds = 2,
            usage = u.actual_micros == null ? null : new { u.input_tokens, u.output_tokens, cost_micros = u.actual_micros, currency = "USD" }
        }, status == 202 ? url : null);
    }
    public async Task<Reply> GetUsage(Call c, Guid id)
    {
        c.Who.Need("llm.chat");
        await Owned(c, false);
        if (!c.Who.Agent!.can_chat) throw new Fault(403, "SCOPE_DENIED");
        return UsageReply(await Usages.SingleOrDefaultAsync(u => u.usage_id == id && u.trace_id == c.Trace) ?? throw new Fault(404, "NOT_FOUND"), false);
    }
    public async Task<Reply> Chat(Call c, ModelRouter router)
    {
        c.Who.Need("llm.chat");
        var a = c.Who.Agent!;
        if (!a.can_chat) throw new Fault(403, "SCOPE_DENIED");
        c.Body.Fields("messages", "task_tier", "max_output_tokens");
        var tier = c.Body.Str("task_tier");
        if (tier is not ("cheap_fast" or "reasoning")) throw new Fault(400, "INVALID_TIER");
        var route = router.Get(tier);
        bool cheap = tier == "cheap_fast";
        var limit = (int)c.Body.Num("max_output_tokens", cheap ? 512 : 2048);
        var messages = c.Body.GetProperty("messages");
        if (messages.ValueKind != JsonValueKind.Array || messages.GetArrayLength() is < 1 or > 32) throw new Fault(400, "INVALID_MESSAGES");
        var safe = new List<object>();
        foreach (var m in messages.EnumerateArray())
        {
            m.Fields("role", "content");
            var role = m.Str("role");
            if (role is not ("user" or "assistant")) throw new Fault(400, "INVALID_ROLE");
            var content = Regex.Replace(m.Str("content", 32000), @"[\w.+-]+@[\w.-]+|\b(?:\+84|0)\d{9}\b|(?i:bearer\s+\S+)", "[REDACTED]", RegexOptions.NonBacktracking);
            safe.Add(new { role, content });
        }
        var input = JsonSerializer.SerializeToElement(safe);
        int bound = Encoding.UTF8.GetByteCount(Canon.Write(input)) + (route.Backend is "ollama" or "compatible" ? 1024 : 32);
        if (bound > (cheap ? 4096 : 8192)) throw new Fault(400, "INPUT_LIMIT");
        var run = await Owned(c, false);
        if (await Usages.AnyAsync(x => x.provider == route.Backend && x.model == route.Model && x.error_code == "RATE_BREACH")) throw new Fault(503, "PROVIDER_DISABLED");
        var hash = Canon.Mac(Env("MAC_SECRET"), Canon.Json(new { c.Trace, c.Body }));
        var u = new Usage
        {
            trace_id = c.Trace,
            idempotency_key = c.Key,
            agent_id = a.agent_id,
            user_id = c.Who.User.user_id,
            request_hash = hash,
            task_tier = tier,
            model = route.Model,
            provider = route.Backend,
            status = "RESERVED",
            price_version = route.Backend == "mock" ? "lab-1" : $"{route.Backend}:{route.Input}:{route.Output}",
            input_rate = route.Input,
            output_rate = route.Output,
            input_bound = bound,
            output_limit = limit
        };
        u.reserved_micros = Cost.Total(u, bound, limit);
        await using (var tx = await Database.BeginTransactionAsync())
        {
            await Lock("agent:" + a.agent_id);
            var prior = await Usages.SingleOrDefaultAsync(x => x.idempotency_key == c.Key);
            if (prior != null) return prior.request_hash == hash ? UsageReply(prior, true) : throw new Fault(409, "KEY_REUSE");
            u.created_at = await Now();
            if (run.expires_at <= u.created_at) throw new Fault(409, "TRACE_EXPIRED");
            u.budget_day = DateOnly.FromDateTime(u.created_at);
            u.error_code = await Reserve(u, a, run);
            if (u.error_code != null) u.status = "BLOCKED";
            Usages.Add(u);
            await Audit(c.Trace, "LLM_" + u.status, new { u.usage_id, u.reserved_micros, u.error_code, u.model }, c.Who);
            await tx.CommitAsync();
        }
        if (u.status == "BLOCKED") return UsageReply(u, true);
        await using (var tx = await Database.BeginTransactionAsync())
        {
            u.sent_at = await Now(); u.status = "SENT";
            await Audit(c.Trace, "LLM_SENT", new { u.usage_id }, c.Who);
            await tx.CommitAsync();
        }
        try
        {
            var response = await route.Provider.Chat(u, input);
            u.response_ciphertext = Encrypt(u, response.Message);
            u.purge_at = DateTime.UtcNow.AddMinutes(15);
            u.provider_request_id = response.RequestId;
            u.actual_micros = Cost.Total(u, response.Input, response.Output);
            u.input_tokens = response.Input; u.output_tokens = response.Output;
            u.settled_at = DateTime.UtcNow; u.status = "SETTLED";
            if (u.actual_micros > u.reserved_micros || response.Input > bound || response.Output > limit) u.error_code = "RATE_BREACH";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or Fault)
        {
            u.status = "UNKNOWN"; u.error_code = "PROVIDER_UNCONFIRMED";
        }
        await using (var tx = await Database.BeginTransactionAsync())
        {
            await Lock("agent:" + a.agent_id);
            try { await Reserve(u, a, run, true); } catch (RedisException) { u.error_code ??= "CACHE_STALE"; }
            await Audit(c.Trace, "LLM_" + u.status, new { u.usage_id, u.actual_micros, u.error_code, u.input_tokens, u.output_tokens }, c.Who);
            await tx.CommitAsync();
        }
        return UsageReply(u, true);
    }
    public async Task<Reply> Spend(Call c, Dictionary<string, string> q)
    {
        c.Who.Need("finops.read");
        var day = DateOnly.ParseExact(q["day"], "yyyy-MM-dd");
        var a = await Agents.SingleOrDefaultAsync(x => x.agent_id == q["agent_id"]) ?? throw new Fault(404, "NOT_FOUND");
        var all = Usages.Where(x => x.budget_day == day && x.agent_id == a.agent_id);
        long spent = await all.SumAsync(x => x.actual_micros ?? 0);
        long held = await all.Where(x => x.status == "RESERVED" || x.status == "SENT" || x.status == "UNKNOWN").SumAsync(x => x.reserved_micros);
        if (q.TryGetValue("trace_id", out var trace)) all = all.Where(x => x.trace_id == Guid.Parse(trace));
        if (q.TryGetValue("status", out var status)) all = all.Where(x => x.status == status);
        var page = new Page(q, c.Who);
        var items = await all.OrderByDescending(x => x.created_at).ThenBy(x => x.usage_id).Skip(page.Skip).Take(page.Limit + 1)
            .Select(x => new { x.usage_id, x.created_at, x.trace_id, x.task_tier, x.model, x.input_tokens, x.output_tokens, x.reserved_micros, x.actual_micros, x.status, x.error_code }).ToListAsync();
        long budget = (long)(a.daily_budget_usd * 1000000);
        return new(200, new { day, a.agent_id, daily_budget_micros = budget, settled_micros = spent, held_micros = held, remaining_micros = budget - spent - held, items = items.Take(page.Limit), next_cursor = page.Next(items.Count) });
    }
}
