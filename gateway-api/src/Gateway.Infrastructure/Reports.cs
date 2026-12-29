using Gateway.Application;
using Gateway.Domain;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Gateway.Infrastructure;

public sealed partial class Store
{
    public async Task<Reply> Overview(Call c, Dictionary<string, string> q)
    {
        c.Who.Need("audit.read");
        c.Who.Need("finops.read");
        int days = int.Parse(q.GetValueOrDefault("days", "7"));
        if (days is not (1 or 7 or 30)) throw new Fault(400, "INVALID_PERIOD");
        await using var tx = await Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        var now = await Now();
        var start = now.Date.AddDays(1 - days);
        var day = DateOnly.FromDateTime(start);
        var daily = await Ops.Where(x => x.created_at >= start).GroupBy(x => x.created_at.Date)
            .Select(g => new { date = g.Key, allowed = g.Count(o => o.decision == "ALLOW"), denied = g.Count(o => o.decision == "DENY"), review = g.Count(o => o.decision == "REQUIRE_APPROVAL") })
            .OrderBy(x => x.date).ToListAsync();
        var costs = await Usages.Where(x => x.budget_day >= day).GroupBy(x => new { x.agent_id, x.provider, x.model })
            .Select(g => new
            {
                g.Key.agent_id,
                g.Key.provider,
                g.Key.model,
                calls = g.Count(),
                blocked = g.Count(x => x.status == "BLOCKED"),
                spent = g.Sum(x => x.actual_micros ?? 0),
                held = g.Sum(x => x.status == "UNKNOWN" || x.status == "RESERVED" || x.status == "SENT" ? x.reserved_micros : 0)
            })
            .OrderByDescending(x => x.spent).ToListAsync();
        var pending = await Tickets.CountAsync(x => x.status == "PENDING" && x.expires_at > now);
        var reconciling = await Jobs.CountAsync(x => x.status == "RECONCILING");
        await tx.CommitAsync();
        return new(200, new { now, start, days, daily, costs, pending, reconciling });
    }

    public async Task<Reply> Notifications(Call c, bool mark)
    {
        c.Who.Need("audit.read");
        var key = "notices:" + Database.GetDbConnection().Database + ":" + c.Who.User.user_id;
        string[] types = ["AGENT_STOPPED", "AGENT_SUSPENDED", "RECONCILING", "FAILED", "LOOP_BLOCKED", "LLM_UNKNOWN", "LLM_BLOCKED", "TICKET_CREATED", "EXPIRED"];
        var alerts = Logs.Where(x => types.Contains(x.event_type));
        if (mark)
        {
            long upto = c.Body.Num("through");
            if (!await alerts.AnyAsync(x => x.seq == upto)) throw new Fault(400, "INVALID_EVENT");
            await Redis.ScriptEvaluateAsync("if tonumber(redis.call('GET',KEYS[1]) or '0') < tonumber(ARGV[1]) then redis.call('SET',KEYS[1],ARGV[1],'EX',2592000) end return 1", [key], [upto]);
            return new(204, new { });
        }
        long.TryParse((await Redis.StringGetAsync(key)).ToString(), out long seen);
        var items = await alerts.OrderByDescending(x => x.seq).Take(50).Select(x => new { x.seq, x.occurred_at, x.event_type, x.trace_id }).ToListAsync();
        return new(200, new { items, seen, unread = items.Count(x => x.seq > seen) });
    }
}
