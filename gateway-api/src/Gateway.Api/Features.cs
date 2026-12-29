using Gateway.Application;
using Gateway.Domain;
using Gateway.Infrastructure;
using MediatR;
using System.Text.Json;

static partial class Features
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<Orders>();
        services.AddSingleton(new ModelRouter());
        services.AddScoped<Engine>();
        services.AddScoped<IOperations>(s => s.GetRequiredService<Engine>());
        services.AddHostedService<Worker>();
    }
    public static Task<Reply> Route(HttpContext ctx, ISender sender, Store db, string path, Call call)
    {
        var req = ctx.Request;
        string[] parts = path.Split('/');
        if (req.Method != "GET") Store.Healthy();
        if (path == "gateway/tools/execute" && req.Method == "POST") return sender.Send(new ExecuteTool(call));
        if (parts is ["operations", var op] && req.Method == "GET") return db.Result(call, Guid.Parse(op));
        if (parts[0] is "play" or "registry") return Playground.Route(db, call, req.Method, parts, sender, ctx.RequestServices.GetRequiredService<ModelRouter>());
        if (parts[0] == "directory") return DirectoryApi.Route(db, call, req.Method, parts);
        if (path == "simulation" && req.Method == "POST") return db.Simulate(call);
        if (parts[0] == "policies" && parts.Length <= 2)
        {
            if (req.Method == "DELETE") call = call with { Body = JsonSerializer.SerializeToElement(new { change_reason = req.Headers["X-Change-Reason"].ToString() }) };
            return db.PolicyRequest(call, req.Method, parts.ElementAtOrDefault(1), req.Query["tool_name"].FirstOrDefault());
        }
        var engine = ctx.RequestServices.GetRequiredService<Engine>();
        var query = req.Query.ToDictionary(p => p.Key, p => p.Value.ToString());
        if (path == "overview" && req.Method == "GET") return db.Overview(call, query);
        if (path == "notifications" && req.Method is "GET" or "POST") return db.Notifications(call, req.Method == "POST");
        if (path == "gateway/llm/chat" && req.Method == "POST") return db.Chat(call, ctx.RequestServices.GetRequiredService<ModelRouter>());
        if (req.Method == "GET")
        {
            if (parts is ["gateway", "llm", "usage", var usage]) return db.GetUsage(call, Guid.Parse(usage));
            if (path == "finops/usage") return db.Spend(call, query);
            if (path == "audit/verify") return db.Verify(call.Who);
            if (parts is ["audit", "traces", var trace]) return db.TraceEvents(call, Guid.Parse(trace), query);
        }
        if (parts[0] == "approvals")
        {
            if (req.Method == "GET" && parts.Length <= 2) return engine.Inbox(call, parts.Length == 2 ? Guid.Parse(parts[1]) : null, query);
            if (req.Method == "POST" && parts.Length == 3 && parts[2] is "approve" or "reject")
                return engine.Decide(call, Guid.Parse(parts[1]), parts[2] == "approve");
        }
        throw new Fault(404, "NOT_FOUND");
    }
}
class Worker(IServiceScopeFactory factory, ILogger<Worker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var expiry = DateTime.MinValue;
        var verify = DateTime.MinValue;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var scope = factory.CreateScope();
                var engine = scope.ServiceProvider.GetRequiredService<Engine>();
                var db = scope.ServiceProvider.GetRequiredService<Store>();
                if (DateTime.UtcNow >= verify)
                {
                    await db.Verify(null);
                    verify = DateTime.UtcNow.AddSeconds(60);
                    await db.Maintenance();
                }
                Store.Healthy();
                if (DateTime.UtcNow >= expiry) { await engine.Expire(); expiry = DateTime.UtcNow.AddSeconds(1); }
                if (await engine.Dispatch()) continue;
            }
            catch (Exception e) { log.LogWarning("Worker failed {Type} {Stack}", e.GetType().Name, e.StackTrace); }
            await Task.Delay(200, stop);
        }
    }
}
