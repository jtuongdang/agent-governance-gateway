using Gateway.Application;
using Gateway.Domain;
using Gateway.Infrastructure;
using MediatR;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

static class Playground
{
    public static async Task<Reply> Route(Store db, Call c, string method, string[] path, ISender sender, ModelRouter router)
    {
        if (path[0] == "registry")
        {
            c.Who.Need("policies.read");
            if (method == "GET" && path.Length == 1) return new(200, new { items = await db.Tools.OrderBy(x => x.tool_name).ToListAsync() });
            c.Who.Need("policies.write");
            if (!c.Who.Mfa) throw new Fault(403, "MFA_REQUIRED");
            if (method != "PUT" || path.Length != 2) throw new Fault(400, "INVALID_ROUTE");
            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Lock("policies");
            var tool = await db.Tools.SingleOrDefaultAsync(x => x.tool_name == path[1]) ?? throw new Fault(404, "NOT_FOUND");
            Store.CheckVersion(c, tool.version);
            c.Body.Fields("enabled", "reason");
            tool.enabled = c.Body.GetProperty("enabled").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new Fault(400, "INVALID_FLAG") };
            tool.policy_epoch++;
            await db.Record(c.Who, "TOOL_CHANGED", new { tool.tool_name, tool.enabled, reason = c.Body.Str("reason", 200) });
            await tx.CommitAsync();
            return new(200, tool);
        }
        c.Who.Need("llm.chat");
        var agent = await db.Agents.AsNoTracking().SingleOrDefaultAsync(x => x.agent_id == "playground" && x.active && x.can_chat) ?? throw new Fault(403, "PLAYGROUND_DISABLED");
        c = c with { Who = c.Who with { Agent = agent } };
        if (method == "GET" && path is ["play", "models"]) return new(200, new { models = new[] { router.Fast, router.Reason }.Select(x => new { x.Model, x.Backend, x.Input, x.Output }) });
        if (method == "POST" && path is ["play", "chat"])
        {
            c.Body.Fields("content", "tier");
            var content = c.Body.Str("content", 3000);
            var tier = c.Body.Str("tier");
            router.Get(tier);
            var trace = JsonSerializer.SerializeToElement((await db.Create(c.Who)).Body).GetProperty("trace_id").GetGuid();
            return await db.Chat(c with
            {
                Trace = trace,
                Key = Guid.NewGuid(),
                Body = JsonSerializer.SerializeToElement(new
                {
                    task_tier = tier,
                    max_output_tokens = 512,
                    messages = new[] { new { role = "user", content } }
                })
            }, router);
        }
        if (path.Length != 4) throw new Fault(404, "NOT_FOUND");
        c = c with { Trace = Guid.Parse(path[2]) };
        var id = Guid.Parse(path[3]);
        if (method == "GET" && path[1] == "result") return await db.Result(c, id);
        if (method == "POST" && path[1] == "confirm")
        {
            c.Body.Fields();
            var usage = await db.GetUsage(c, id);
            var message = JsonSerializer.SerializeToElement(usage.Body).GetProperty("message");
            if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("tool_calls", out var tools) || tools.ValueKind != JsonValueKind.Array || tools.GetArrayLength() != 1)
                throw new Fault(409, "NO_PROPOSAL");
            var tool = tools[0];
            var body = JsonSerializer.SerializeToElement(new { tool_name = tool.Str("tool_name"), args = tool.GetProperty("args"), ai_rationale = "Playground " + id });
            return await sender.Send(new ExecuteTool(c with { Body = body, Key = id }));
        }
        throw new Fault(404, "NOT_FOUND");
    }
}
