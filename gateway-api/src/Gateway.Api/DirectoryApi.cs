using Gateway.Domain;
using Gateway.Application;
using Gateway.Infrastructure;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using OtpNet;

static class DirectoryApi
{
    static readonly Dictionary<string, Person> Roles = JsonSerializer.Deserialize<Person[]>(File.ReadAllText(Store.Env("USERS_FILE")))!.ToDictionary(x => x.role);
    static string Name(string id) => Regex.IsMatch(id, @"\A[a-z][a-z0-9._-]{2,63}\z") ? id : throw new Fault(400, "INVALID_NAME");
    static bool Flag(JsonElement j, string k) => j.GetProperty(k).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw new Fault(400, "INVALID_FLAG")
    };
    public static async Task<Reply> Route(Store db, Call c, string method, string[] path)
    {
        c.Who.Need("directory.manage");
        if (method == "GET" && path is ["directory", "alerts"])
        {
            var alerts = await db.Logs.AsNoTracking().Where(x => x.event_type == "AGENT_SUSPENDED" || x.event_type == "AGENT_STOPPED" || x.event_type == "LOOP_BLOCKED")
                .OrderByDescending(x => x.seq).Take(100).Select(x => new { x.trace_id, x.event_type, x.event_data, x.occurred_at }).ToListAsync();
            return new(200, new { items = alerts });
        }
        if (method == "GET" && path.Length == 1) return new(200, new
        {
            users = await (from a in db.Accounts
                           join p in db.People on a.user_id equals p.user_id
                           orderby a.login
                           select new { a.login, p.user_id, p.role, p.branch, p.department, p.active, p.version, sso = a.federated != null }).ToListAsync(),
            roles = Roles.Values.Select(p => new { p.role, p.permissions, p.department }),
            agents = await db.Agents.OrderBy(x => x.agent_id).Select(x => new { x.agent_id, x.active, x.can_chat, x.tools, x.daily_budget_usd, x.max_cost_per_trace, x.loop_limit, x.version }).ToListAsync(),
            tools = await db.Tools.OrderBy(t => t.tool_name).Select(t => t.tool_name).ToListAsync(),
            sso = Sessions.Sso
        });
        if (!c.Who.Mfa) throw new Fault(403, "MFA_REQUIRED");
        if (method == "POST" && path is ["directory", "stop", var target])
        {
            await using var stop = await db.Database.BeginTransactionAsync();
            await db.Lock("policies");
            var agent = await db.Agents.SingleOrDefaultAsync(x => x.agent_id == target) ?? throw new Fault(404, "NOT_FOUND");
            Store.CheckVersion(c, agent.version);
            agent.active = false;
            await db.Record(c.Who, "AGENT_STOPPED", new { agent.agent_id, reason = c.Body.Str("reason", 200) });
            await stop.CommitAsync();
            return new(200, new { agent.active });
        }
        bool create = method == "POST" && path.Length == 2;
        if (!create && !(method == "PUT" && path.Length == 3)) throw new Fault(400, "INVALID_ROUTE");
        var j = c.Body;
        var resource = path[1];
        string id = Name(create ? j.Str("id") : path[2]);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Lock("directory");
        object? credentials = null;
        object change;
        if (resource == "users")
        {
            if (!Roles.TryGetValue(j.Str("role"), out var r)) throw new Fault(400, "INVALID_ROLE");
            string branch = j.Str("branch");
            if (branch is not ("HCM" or "HN")) throw new Fault(400, "INVALID_BRANCH");
            Person p;
            if (create)
            {
                p = new Person { user_id = Guid.NewGuid() };
                db.People.Add(p);
                if (j.TryGetProperty("subject", out _))
                {
                    if (!Sessions.Sso) throw new Fault(400, "SSO_DISABLED");
                    db.Accounts.Add(new Account { user_id = p.user_id, login = id, federated = Sessions.Federated(j.Str("subject", 255)) });
                }
                else
                {
                    if (!Sessions.Local) throw new Fault(400, "SSO_ONLY");
                    string password = Canon.Hex(RandomNumberGenerator.GetBytes(20)), seed = Base32Encoding.ToString(RandomNumberGenerator.GetBytes(20));
                    db.Accounts.Add(Sessions.Enroll(id, p.user_id, password, seed));
                    credentials = new { password, seed };
                }
            }
            else
            {
                p = await (from a in db.Accounts join person in db.People on a.user_id equals person.user_id where a.login == id select person)
                    .SingleOrDefaultAsync() ?? throw new Fault(404, "NOT_FOUND");
                Store.CheckVersion(c, p.version);
                if (p.user_id == c.Who.User.user_id) throw new Fault(403, "SELF_EDIT");
            }
            p.role = r.role; p.permissions = r.permissions; p.department = r.department;
            p.active = Flag(j, "active"); p.branch = branch;
            change = new { p.user_id, p.role, p.branch, p.active };
        }
        else if (resource == "agents")
        {
            var a = create ? new Agent { agent_id = id } : await db.Agents.SingleOrDefaultAsync(x => x.agent_id == id) ?? throw new Fault(404, "NOT_FOUND");
            if (create) db.Agents.Add(a); else Store.CheckVersion(c, a.version);
            var tools = j.GetProperty("tools");
            if (tools.ValueKind != JsonValueKind.Array || tools.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String)) throw new Fault(400, "INVALID_TOOLS");
            a.tools = tools.Deserialize<string[]>()!.Distinct().ToArray();
            if (a.tools.Except(await db.Tools.Select(x => x.tool_name).ToArrayAsync()).Any()) throw new Fault(400, "INVALID_TOOLS");
            a.can_chat = Flag(j, "can_chat"); a.active = Flag(j, "active");
            a.daily_budget_usd = j.Num("daily_cents", 1000000) / 100m;
            a.max_cost_per_trace = j.Num("trace_cents", 1000000) / 100m;
            if (a.daily_budget_usd < a.max_cost_per_trace) throw new Fault(400, "INVALID_BUDGET");
            a.loop_limit = (int)j.Num("loop_limit", 100);
            bool rotated = create || Flag(j, "rotate");
            if (rotated && id == "playground") throw new Fault(400, "CONSOLE_ONLY");
            if (rotated)
            {
                var key = Canon.Hex(RandomNumberGenerator.GetBytes(32));
                a.key_hash = Canon.Mac(Store.Env("PEPPER"), key);
                credentials = new { key };
            }
            change = new { a.tools, a.active, a.can_chat, rotated, a.loop_limit, daily_cents = (long)(a.daily_budget_usd * 100), trace_cents = (long)(a.max_cost_per_trace * 100) };
        }
        else throw new Fault(404, "NOT_FOUND");
        await db.Record(c.Who, create ? "DIRECTORY_CREATED" : "DIRECTORY_UPDATED", new { resource, id, change });
        await tx.CommitAsync();
        return new(create ? 201 : 200, new { id, credentials });
    }
}
