using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Gateway.Domain;
using Gateway.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OtpNet;
using StackExchange.Redis;

static class Sessions
{
    static readonly PasswordHasher<Account> Passwords = new();
    static readonly string Dummy = Passwords.HashPassword(new Account(), Guid.NewGuid().ToString());
    static readonly string? Authority = Environment.GetEnvironmentVariable("OIDC_AUTHORITY")?.TrimEnd('/');
    public static bool Sso => !string.IsNullOrEmpty(Authority);
    public static bool Local => Environment.GetEnvironmentVariable("SSO_ONLY") != "yes";
    static string Origin => Store.Env("PUBLIC_ORIGIN").TrimEnd('/');
    const string Cookie = "agg.session";
    record Session(Guid Id, long Version, DateTime AuthTime, DateTime End);
    public static string Federated(string subject) => Canon.Hash(Authority + "\n" + subject);

    public static void Configure(IServiceCollection services)
    {
        if (!Local && !Sso) throw new InvalidOperationException("Configure an IdP before disabling local login");
        if (!Sso) return;
        if (!Authority!.StartsWith("https://") || !Origin.StartsWith("https://")) throw new Exception("HTTPS required for SSO");
        services.AddAuthentication().AddCookie("unused").AddOpenIdConnect("oidc", options =>
        {
            options.SignInScheme = "unused";
            options.Authority = Authority;
            if (Environment.GetEnvironmentVariable("OIDC_CA_FILE") is { Length: > 0 } ca)
            {
                var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
                policy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(File.ReadAllText(ca)));
                options.BackchannelHttpHandler = new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    SslOptions = { CertificateChainPolicy = policy }
                };
            }
            options.ClientId = Store.Env("OIDC_CLIENT_ID");
            options.ClientSecret = Store.Env("OIDC_CLIENT_SECRET");
            options.CallbackPath = "/v1/auth/callback";
            options.ResponseType = "code";
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.MaxAge = TimeSpan.FromMinutes(5);
            options.Events.OnRedirectToIdentityProvider = c =>
            {
                c.ProtocolMessage.RedirectUri = Origin + options.CallbackPath;
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = async c =>
            {
                // Only after the OIDC handler has verified signature, nonce and state.
                c.HandleResponse();
                var user = c.Principal!;
                var subject = user.FindFirst("sub")?.Value;
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                if (string.IsNullOrEmpty(subject) || !user.HasClaim("amr", "mfa") ||
                    !long.TryParse(user.FindFirst("auth_time")?.Value, out long t) || t < now - 300 || t > now)
                    throw new Fault(403, "FRESH_MFA_REQUIRED");
                var db = c.HttpContext.RequestServices.GetRequiredService<Store>();
                var account = await db.Accounts.SingleOrDefaultAsync(a => a.federated == Federated(subject))
                    ?? throw new Fault(403, "NOT_ENROLLED");
                await Issue(c.HttpContext, db, account, DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime);
                c.Response.Redirect("/");
            };
            options.Events.OnRemoteFailure = c => { c.HandleResponse(); c.Response.Redirect("/?login=failed"); return Task.CompletedTask; };
        });
    }
    static byte[] Secret => Convert.FromHexString(Store.Env("AUTH_SECRET"));
    public static Account Enroll(string login, Guid id, string password, string seed)
    {
        var a = new Account { login = login, user_id = id };
        a.password_hash = Passwords.HashPassword(a, password);
        using var aes = new AesGcm(Secret, 16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var raw = Base32Encoding.ToBytes(seed);
        byte[] output = new byte[raw.Length], tag = new byte[16];
        aes.Encrypt(nonce, raw, output, tag, id.ToByteArray());
        a.protected_seed = Convert.ToBase64String([.. nonce, .. tag, .. output]);
        return a;
    }
    static Totp Authenticator(Account a)
    {
        using var aes = new AesGcm(Secret, 16);
        var data = Convert.FromBase64String(a.protected_seed!);
        var raw = new byte[data.Length - 28];
        aes.Decrypt(data[..12], data[28..], data[12..28], raw, a.user_id.ToByteArray());
        return new Totp(raw);
    }
    public static async Task Bootstrap(Store db)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Lock("bootstrap");
        if (await db.Accounts.AnyAsync()) return;
        foreach (var row in JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(Store.Env("ENROLL_FILE")))!)
        {
            Guid id = Guid.Parse(row.Str("id"));
            if (!await db.People.AnyAsync(x => x.user_id == id))
                db.People.Add(JsonSerializer.Deserialize<Person[]>(File.ReadAllText(Store.Env("USERS_FILE")))!.Single(p => p.user_id == id));
            db.Accounts.Add(Enroll(row.Str("login"), id, row.Str("password"), row.Str("seed")));
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }
    static string Key(string token) => "session:" + Canon.Hash(token);
    static async Task Issue(HttpContext ctx, Store db, Account a, DateTime auth)
    {
        Store.Healthy();
        var p = await db.People.AsNoTracking().SingleOrDefaultAsync(x => x.user_id == a.user_id && x.active)
            ?? throw new Fault(401, "INVALID_CREDENTIALS");
        var end = DateTime.UtcNow.AddMinutes(30);
        var token = Canon.Hex(RandomNumberGenerator.GetBytes(32));
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Record(new(p, null, end, true), "SESSION_OPENED", new { p.user_id });
        await tx.CommitAsync();
        await db.Redis.StringSetAsync(Key(token), JsonSerializer.Serialize(new Session(p.user_id, p.version, auth, end)), TimeSpan.FromMinutes(30));
        ctx.Response.Cookies.Append(Cookie, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/v1",
            Secure = ctx.Request.IsHttps || Environment.GetEnvironmentVariable("PUBLIC_ORIGIN")?.StartsWith("https://") == true,
            Expires = end
        });
    }
    static void CheckClient(HttpContext ctx)
    {
        if (ctx.Request.Headers["X-Sentinel"] != "console") throw new Fault(403, "CONSOLE_REQUIRED");
    }
    public static async Task<Actor?> Current(HttpContext ctx, Store db)
    {
        CheckClient(ctx);
        if (!ctx.Request.Cookies.TryGetValue(Cookie, out var token)) return null;
        var json = await db.Redis.StringGetAsync(Key(token));
        if (!json.HasValue) return null;
        var s = JsonSerializer.Deserialize<Session>(json.ToString())!;
        if (s.End <= DateTime.UtcNow) return null;
        var p = await db.People.AsNoTracking().SingleOrDefaultAsync(x => x.user_id == s.Id && x.active && x.version == s.Version);
        return p == null ? null : new Actor(p, null, s.End, s.AuthTime > DateTime.UtcNow.AddMinutes(-5));
    }
    public static void Map(WebApplication app)
    {
        if (Sso)
        {
            app.UseAuthentication();
            app.MapGet("/v1/auth/sso", (HttpContext ctx) => ctx.ChallengeAsync("oidc"));
        }
        app.MapGet("/v1/auth/session", async (HttpContext ctx, Store db) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var who = await Current(ctx, db);
            return new
            {
                sso = Sso,
                local = Local,
                session = who == null ? null : new
                {
                    who.User.role,
                    who.User.branch,
                    who.User.permissions,
                    exp = new DateTimeOffset(who.Expires).ToUnixTimeSeconds(),
                    token = ""
                }
            };
        });
        app.MapPost("/v1/auth/logout", async (HttpContext ctx, Store db) =>
        {
            CheckClient(ctx);
            if (ctx.Request.Cookies.TryGetValue(Cookie, out var token)) await db.Redis.KeyDeleteAsync(Key(token));
            ctx.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/v1" });
            return Results.NoContent();
        });
        app.MapPost("/v1/auth/login", async (HttpContext ctx, Store db) =>
        {
            CheckClient(ctx);
            if (!Local) throw new Fault(403, "SSO_ONLY");
            var j = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            j.Fields("login", "password", "otp");
            string login = j.Str("login", 64).ToLowerInvariant(), password = j.Str("password", 256), otp = j.Str("otp", 6);
            var rate = "login:" + Canon.Hash(login) + ":" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 300;
            var hits = await db.Redis.StringIncrementAsync(rate);
            if (hits == 1) await db.Redis.KeyExpireAsync(rate, TimeSpan.FromMinutes(6));
            if (hits > 8) throw new Fault(429, "LOGIN_LIMIT");
            var a = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.login == login);
            var verified = Passwords.VerifyHashedPassword(a ?? new Account(), a?.password_hash ?? Dummy, password);
            if (a?.password_hash == null || verified == PasswordVerificationResult.Failed ||
                !Authenticator(a).VerifyTotp(otp, out var step, new VerificationWindow(1, 1)) ||
                !await db.Redis.StringSetAsync($"otp:{a.user_id}:{step}", "used", TimeSpan.FromMinutes(2), When.NotExists))
                throw new Fault(401, "INVALID_CREDENTIALS");
            await Issue(ctx, db, a, DateTime.UtcNow);
            await db.Redis.KeyDeleteAsync(rate);
            return Results.NoContent();
        });
    }
}
