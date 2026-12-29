using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
var rsa = RSA.Create();
rsa.ImportFromPem(File.ReadAllText(Environment.GetEnvironmentVariable("SERVICE_PUBLIC")!));
var key = new RsaSecurityKey(rsa);
await using var pool = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("DB")!);
await using (var cmd = pool.CreateCommand("""
CREATE TABLE IF NOT EXISTS orders(
 order_id text primary key, branch text not null, paid_amount bigint not null, refunded_amount bigint not null,
 version bigint not null, check(refunded_amount between 0 and paid_amount));
CREATE TABLE IF NOT EXISTS cases(case_id uuid primary key,order_id text references orders,amount bigint,reason_code text);
CREATE TABLE IF NOT EXISTS receipts(downstream_key uuid primary key,order_id text references orders,hash text,result jsonb);
CREATE TABLE IF NOT EXISTS refunds(refund_id uuid primary key,case_id uuid unique references cases,amount bigint,
 downstream_key uuid unique references receipts, balance_after bigint, ticket_id uuid unique);
CREATE TABLE IF NOT EXISTS notes(note_id uuid primary key, order_id text references orders, body text, downstream_key uuid unique references receipts);
INSERT INTO orders VALUES ('ORD-1001','HCM',1200000,0,7),('ORD-1002','HCM',1200000,250000,7),
('ORD-1003','HN',2000000,0,7),('ORD-1004','HCM',800000,700000,7),
('ORD-1005','HCM',1000000,0,7),('ORD-1006','HCM',500000,500000,7),
('ORD-1007','HCM',2000000,0,7),('ORD-1008','HCM',2000000,0,7),('ORD-1009','HCM',2000000,0,7) ON CONFLICT DO NOTHING;
INSERT INTO cases VALUES ('cd710278-72e8-4241-a502-4ef5a261b801','ORD-1001',600000,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b802','ORD-1002',300000,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b803','ORD-1005',300000,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b804','ORD-1005',300000,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b805','ORD-1007',500000,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b806','ORD-1008',500001,'RETURN'),
('cd710278-72e8-4241-a502-4ef5a261b807','ORD-1009',1100000,'RETURN') ON CONFLICT DO NOTHING;
""")) await cmd.ExecuteNonQueryAsync();

app.MapGet("/health", () => Results.Ok());
app.MapMethods("/internal/orders/{id}/{action?}", ["POST", "GET"], async Task<IResult> (string id, string? action, HttpRequest r) =>
{
    if ((r.Method == "GET" && action != null) || (r.Method == "POST" && action is not ("notes" or "refund"))) return Results.NotFound();
    JwtSecurityToken token;
    try
    {
        new JwtSecurityTokenHandler().ValidateToken(r.Headers.Authorization.ToString().Substring(7), new TokenValidationParameters
        {
            IssuerSigningKey = key,
            ValidAlgorithms = ["RS256"],
            ValidIssuer = "gateway",
            ValidAudience = "mock-orders",
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = true
        }, out var parsed);
        token = (JwtSecurityToken)parsed;
    }
    catch { return Results.Unauthorized(); }
    string Claim(string n) => token.Payload.GetValueOrDefault(n)?.ToString() ?? "";
    string body = await new StreamReader(r.Body).ReadToEndAsync();
    string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    if (Claim("path") != r.Path + r.QueryString.ToString() || Claim("method") != r.Method || Claim("digest") != digest ||
       Claim("branch") != r.Headers["X-Branch"] || Claim("department") != "Sales") return Results.Unauthorized();
    await using var db = await pool.OpenConnectionAsync();
    await using var tx = await db.BeginTransactionAsync();
    NpgsqlCommand Q(string sql, params object[] values)
    {
        var q = new NpgsqlCommand(sql, db, tx);
        foreach (var v in values) q.Parameters.Add(new NpgsqlParameter { Value = v });
        return q;
    }
    var order = Q("select branch,paid_amount,refunded_amount,version from orders where order_id=$1 for update", id);
    long paid, refunded, version;
    string branch;
    await using (var rd = await order.ExecuteReaderAsync())
    {
        if (!await rd.ReadAsync() || rd.GetString(0) != Claim("branch")) return Results.NotFound();
        branch = rd.GetString(0); paid = rd.GetInt64(1); refunded = rd.GetInt64(2); version = rd.GetInt64(3);
    }
    if ((DateTime)(await Q("select clock_timestamp()").ExecuteScalarAsync())! >= token.ValidTo) return Results.Unauthorized();
    if (action == null && r.Query["view"] != "receipt")
    {
        if (r.Headers.IfMatch.Count > 0 && r.Headers.IfMatch != $"\"{version}\"") return Results.StatusCode(412);
        return Results.Ok(new
        {
            order_id = id,
            branch,
            department = "Sales",
            version,
            paid_amount = paid,
            refunded_amount = refunded,
            currency = "VND",
            status = refunded == 0 ? "PAID" : refunded == paid ? "REFUNDED" : "PARTIALLY_REFUNDED"
        });
    }
    if (!Guid.TryParse(Claim("key"), out var op)) return Results.BadRequest();
    var hash = Claim("hash");
    await using (var rd = await Q("select hash,result::text from receipts where downstream_key=$1 and order_id=$2", op, id).ExecuteReaderAsync())
    {
        if (await rd.ReadAsync())
        {
            if (rd.GetString(0) != hash) return Results.Conflict();
            r.HttpContext.Response.Headers["X-Receipt-Id"] = op.ToString();
            var saved = JsonSerializer.Deserialize<JsonElement>(rd.GetString(1));
            return action == null ? Results.Ok(new { found = true, result = saved }) : Results.Ok(saved);
        }
    }
    if (action == null) return Results.Ok(new { found = false });
    if (r.Headers["Idempotency-Key"] != op.ToString() || Claim("version") != version.ToString() || r.Headers.IfMatch != $"\"{version}\"") return Results.StatusCode(412);
    var args = JsonSerializer.Deserialize<JsonElement>(body);
    Guid item = Guid.NewGuid(), caseId = Guid.Empty;
    long amount = 0;
    object result;
    Guid? ticket = Guid.TryParse(Claim("ticket"), out var t) ? t : null;
    if (action == "refund")
    {
        amount = args.GetProperty("amount").GetInt64();
        caseId = args.GetProperty("case_id").GetGuid();
        if (amount <= 0 || amount > paid - refunded || args.GetProperty("currency").GetString() != "VND") return Results.Conflict();
        if (refunded + amount > 1000000 && (string.IsNullOrEmpty(Claim("reviewer")) || Claim("reviewer") == Claim("approver") || Claim("reviewer") == Claim("user"))) return Results.StatusCode(403);
        if (refunded + amount > 500000 && (ticket != op || string.IsNullOrEmpty(Claim("approver")) || Claim("approver") == Claim("user"))) return Results.StatusCode(403);
        if (await Q("select 1 from cases where case_id=$1 and order_id=$2 and amount=$3 and reason_code=$4", caseId, id, amount, args.GetProperty("reason_code").GetString()!).ExecuteScalarAsync() == null) return Results.Conflict(new { code = "INVALID_CASE" });
        if (await Q("select 1 from refunds where case_id=$1", caseId).ExecuteScalarAsync() != null) return Results.Conflict(new { code = "CASE_ALREADY_REFUNDED" });
        result = new { order_id = id, refund_id = item, amount, currency = "VND", remaining = paid - refunded - amount, version = version + 1 };
    }
    else result = new { order_id = id, note_id = item, version = version + 1 };
    await Q("insert into receipts values($1,$2,$3,$4::jsonb)", op, id, hash, JsonSerializer.Serialize(result)).ExecuteNonQueryAsync();
    if (action == "refund") await Q("insert into refunds values($1,$2,$3,$4,$5,$6)", item, caseId, amount, op, paid - refunded - amount, (object?)ticket ?? DBNull.Value).ExecuteNonQueryAsync();
    else await Q("insert into notes values($1,$2,$3,$4)", item, id, args.GetProperty("text").GetString()!, op).ExecuteNonQueryAsync();
    await Q("update orders set refunded_amount=refunded_amount+$1,version=version+1 where order_id=$2", amount, id).ExecuteNonQueryAsync();
    await tx.CommitAsync();
    if (Environment.GetEnvironmentVariable("AGG_TEST") == "1")
    {
        if (id == "ORD-1008") r.HttpContext.Abort();
        if (id == "ORD-1004" && action == "notes") await Task.Delay(4000);
    }
    r.HttpContext.Response.Headers["X-Receipt-Id"] = op.ToString();
    return Results.Ok(result);
});
app.Run();
