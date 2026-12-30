using Gateway.Application;
using Gateway.Domain;
using Gateway.Infrastructure;
using Microsoft.EntityFrameworkCore;
using MediatR;
using StackExchange.Redis;
using System.Text.Json;
using Prometheus;

var b = WebApplication.CreateBuilder(args);
b.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 65536);
b.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(Store.Env("REDIS")));
b.Services.AddDbContext<Store>(o => o.UseNpgsql(Store.Env("DB")));
b.Services.AddSingleton<Identity>();
b.Services.AddScoped<ITraceStore>(s => s.GetRequiredService<Store>());
b.Services.AddMediatR(c => c.RegisterServicesFromAssemblyContaining<CreateTrace>());
Sessions.Configure(b.Services);
Features.Register(b.Services);
var app = b.Build();
if (Environment.GetEnvironmentVariable("INIT_DB") == "yes")
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<Store>();
    await db.Init();
    await Sessions.Bootstrap(db);
    return;
}
// Load the signing key now: a lazy singleton would only fail on the first order request.
try { app.Services.GetRequiredService<Orders>(); }
catch (Exception ex)
{
    // Exit explicitly: an unhandled exception aborts, which leaves the process spinning as PID 1 in a container.
    Console.Error.WriteLine("Startup failed. " + ex.Message);
    Environment.ExitCode = 1;
    return;
}
app.UseRouting();
app.UseHttpMetrics();
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (Exception ex)
    {
        var error = ex switch
        {
            Fault f => f,
            JsonException or OverflowException or FormatException or KeyNotFoundException or BadHttpRequestException => new Fault(400, "BAD_REQUEST"),
            DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "P1001" } } => new Fault(409, "TICKET_EXPIRED"),
            DbUpdateConcurrencyException => new Fault(409, "CONCURRENT_UPDATE"),
            DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: "23505" } } => new Fault(409, "DUPLICATE"),
            HttpRequestException or TaskCanceledException or RedisException or Npgsql.NpgsqlException => new Fault(503, "DEPENDENCY_UNAVAILABLE"),
            _ => new Fault(500, "INTERNAL")
        };
        if (ctx.Request.Path.StartsWithSegments("/v1") && error.Status is 400 or 401 or 403 or 404 or 409 or 412)
        {
            // Never trust unauthenticated trace headers. Use an independent context after rollback.
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Store>();
                await using var tx = await db.Database.BeginTransactionAsync();
                Guid id = Guid.NewGuid();
                if (ctx.Items["caller"] is Actor actor && actor.Agent != null &&
                    Guid.TryParse(ctx.Response.Headers["X-Trace-Id"], out var requested) &&
                    await db.Runs.AnyAsync(x => x.trace_id == requested && x.agent_id == actor.Agent.agent_id && x.user_id == actor.User.user_id))
                    id = requested;
                else db.Runs.Add(new Run { trace_id = id, kind = "SYSTEM" });
                ctx.Response.Headers["X-Trace-Id"] = id.ToString();
                await db.Audit(id, error.Status == 401 ? "AUTH_DENIED" : "REQUEST_REJECTED", new { code = error.Code, status = error.Status }, ctx.Items["caller"] as Actor);
                await tx.CommitAsync();
            }
            catch (Exception auditError) { app.Logger.LogWarning("Rejection logging failed {Error}", auditError.GetType().Name); }
        }
        if (error.Status >= 500) app.Logger.LogError("Failure {Type} {Stack}", ex.GetType().Name, ex.StackTrace);
        ctx.Response.StatusCode = error.Status;
        await ctx.Response.WriteAsJsonAsync(new
        {
            status = error.Status,
            code = error.Code,
            title = error.Code,
            type = "urn:agg:" + error.Code,
            trace_id = ctx.Response.Headers["X-Trace-Id"].ToString(),
            retryable = error.Status == 503,
            decision = error.Status == 403 ? "DENY" : null,
            risk_tier = error.Status == 403 ? "FORBIDDEN" : null,
            policy_id = (string?)null
        });
    }
});
Sessions.Map(app);
app.MapGet("/health", async (Store db) =>
{
    Store.Ready();
    var ok = await db.Database.CanConnectAsync() && (await db.Redis.PingAsync()).TotalSeconds < 2;
    return Results.Json(new { ok }, statusCode: ok ? 200 : 503);
});
app.MapGet("/metrics", async (HttpContext ctx) =>
{
    var key = Environment.GetEnvironmentVariable("METRICS_KEY");
    if (string.IsNullOrEmpty(key) || !Canon.Same(ctx.Request.Headers.Authorization.ToString(), "Bearer " + key))
    {
        ctx.Response.StatusCode = 401;
        return;
    }
    ctx.Response.ContentType = "text/plain; version=0.0.4; charset=utf-8";
    await Metrics.DefaultRegistry.CollectAndExportAsTextAsync(ctx.Response.Body, ctx.RequestAborted);
});
app.MapMethods("/v1/{**path}", ["GET", "POST", "PUT", "DELETE"], async (HttpContext ctx, Store db, Identity identity, ISender sender, string path) =>
{
    var req = ctx.Request;
    string H(string name) => req.Headers[name].Count == 1 ? req.Headers[name].ToString() : "";
    Guid Id(string n) => Guid.TryParseExact(H(n), "D", out var x) && x != Guid.Empty ? x : throw new Fault(400, "INVALID_HEADER");
    bool delegated = path == "traces" || path.StartsWith("gateway/") || path.StartsWith("operations/");
    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.Headers["X-Trace-Id"] = Guid.NewGuid().ToString();
    if (!Sessions.Local && req.Headers.ContainsKey("Authorization") &&
        (!delegated || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ACCESS_ISSUER")))) throw new Fault(401, "LAB_TOKEN_DISABLED");
    var who = !delegated && !req.Headers.ContainsKey("Authorization")
        ? await Sessions.Current(ctx, db) ?? throw new Fault(401, "INVALID_CREDENTIALS")
        : await identity.Authenticate(db, H("Authorization"), H("X-Agent-Id"), H("X-Agent-Key"), delegated);
    ctx.Items["caller"] = who;
    var body = JsonSerializer.SerializeToElement(new { });
    if (req.Method is "POST" or "PUT")
    {
        if (!req.HasJsonContentType()) throw new Fault(415, "JSON_REQUIRED");
        if (!path.EndsWith("/chat") && req.ContentLength > 16384) throw new Fault(413, "BODY_TOO_LARGE");
        using var doc = await JsonDocument.ParseAsync(req.Body, new JsonDocumentOptions { MaxDepth = 16 });
        body = doc.RootElement.Clone();
        try { Canon.Write(body); } catch (InvalidOperationException) { throw new Fault(400, "INVALID_JSON"); }
        if (!path.EndsWith("/chat") && System.Text.Encoding.UTF8.GetByteCount(body.GetRawText()) > 16384) throw new Fault(413, "BODY_TOO_LARGE");
    }
    Reply reply;
    if (path == "traces" && req.Method == "POST")
    {
        body.Fields();
        Store.Healthy();
        reply = await sender.Send(new CreateTrace(who));
        ctx.Response.Headers["X-Trace-Id"] = JsonSerializer.SerializeToElement(reply.Body).Str("trace_id");
    }
    else
    {
        var trace = delegated ? Id("X-Trace-Id") : Guid.NewGuid();
        ctx.Response.Headers["X-Trace-Id"] = trace.ToString();
        var key = delegated && req.Method == "POST" ? Id("Idempotency-Key") : Guid.Empty;
        var tag = H("If-Match");
        long? version = tag.Length >= 3 && tag[0] == '"' && tag[^1] == '"' && long.TryParse(tag[1..^1], out long v) ? v : null;
        reply = await Features.Route(ctx, sender, db, path, new Call(who, trace, key, body, version));
    }
    if (path.StartsWith("approvals/") && Guid.TryParse(path.Split('/')[1], out var ticketId))
        ctx.Response.Headers["X-Trace-Id"] = (await db.Tickets.Where(t => t.ticket_id == ticketId).Select(t => t.trace_id).SingleAsync()).ToString();
    ctx.Response.StatusCode = reply.Status;
    if (reply.Location != null) ctx.Response.Headers.Location = reply.Location;
    if (reply.Status == 202) ctx.Response.Headers.RetryAfter = "2";
    if (reply.Version != null) ctx.Response.Headers.ETag = $"\"{reply.Version}\"";
    if (reply.Status != 204) await ctx.Response.WriteAsJsonAsync(reply.Body);
});
app.Run();
