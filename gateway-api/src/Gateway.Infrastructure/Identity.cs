using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using Gateway.Domain;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
namespace Gateway.Infrastructure;

public class Identity
{
    readonly RsaSecurityKey key;
    static string Kid => Environment.GetEnvironmentVariable("ACCESS_KID") is { Length: > 0 } v ? v : "lab";
    public Identity()
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(Store.Env("ISSUER_PUBLIC")));
        key = new RsaSecurityKey(rsa) { KeyId = Kid };
    }
    public async Task<Actor> Authenticate(Store db, string bearer, string id, string secret, bool delegated)
    {
        var invalid = new Fault(401, "INVALID_CREDENTIALS");
        if (!bearer.StartsWith("Bearer ") || bearer.Length > 8192) throw invalid;
        JwtSecurityToken jwt;
        try
        {
            new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(bearer[7..], new TokenValidationParameters
            {
                ValidIssuer = Environment.GetEnvironmentVariable("ACCESS_ISSUER") is { Length: > 0 } issuer ? issuer : "agg-lab",
                ValidAudience = delegated ? "gateway-agent" : "gateway-ops",
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = key,
                ValidAlgorithms = ["RS256"],
                ValidTypes = ["at+jwt"],
                ClockSkew = TimeSpan.Zero,
                ValidateLifetime = true
            }, out var parsed);
            jwt = (JwtSecurityToken)parsed;
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException) { throw invalid; }
        var j = jwt.Payload;
        if (jwt.Header.Kid != Kid || jwt.Audiences.Count() != 1 || !Guid.TryParse(jwt.Subject, out var user) ||
           jwt.Subject != j.GetValueOrDefault("user_id")?.ToString() || string.IsNullOrEmpty(jwt.Id) ||
           !j.ContainsKey("nbf") || !j.ContainsKey("iat") || jwt.IssuedAt > DateTime.UtcNow.AddSeconds(30)) throw invalid;
        var p = await db.People.AsNoTracking().SingleOrDefaultAsync(x => x.user_id == user && x.active) ?? throw invalid;
        if (!new[] { "role", "branch", "department", "authz_version" }.All(j.ContainsKey) || p.role != j["role"] as string || p.branch != j["branch"] as string || p.department != j["department"] as string ||
           j["authz_version"].ToString() != p.version.ToString()) throw invalid;
        var perms = jwt.Claims.Where(x => x.Type == "permissions").Select(x => x.Value);
        p.permissions = p.permissions.Intersect(perms).ToArray();
        Agent? agent = null;
        if (delegated)
        {
            if (id == "playground") throw invalid;
            agent = await db.Agents.AsNoTracking().SingleOrDefaultAsync(x => x.agent_id == id && x.active) ?? throw invalid;
            if (!Canon.Same(agent.key_hash, Canon.Mac(Store.Env("PEPPER"), secret))) throw invalid;
            if (j.GetValueOrDefault("agent_id")?.ToString() != id) throw new Fault(403, "DELEGATION_MISMATCH");
        }
        return new(p, agent, jwt.ValidTo, jwt.Claims.Any(x => x.Type == "amr" && x.Value == "mfa") && jwt.IssuedAt > DateTime.UtcNow.AddMinutes(-5));
    }
}
