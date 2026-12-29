using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Gateway.Domain;
namespace Gateway.Infrastructure;

public class Orders
{
    readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        BaseAddress = new Uri(Store.Env("ORDERS_URL")),
        Timeout = TimeSpan.FromSeconds(5)
    };
    readonly SigningCredentials signer;
    public Orders()
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(File.ReadAllText(Store.Env("SERVICE_PRIVATE")));
        signer = new(new RsaSecurityKey(rsa), "RS256");
    }
    public async Task<(int, JsonElement)> Send(string id, string branch, string dept, Guid trace, Operation? op = null, Job? job = null, Ticket? ticket = null, bool lookup = false)
    {
        string path = "/internal/orders/" + id;
        string body = "";
        if (op == null) path += "?view=metadata";
        else if (lookup) path += "?view=receipt&key=" + job!.downstream_key;
        else if (op.tool_name != "orders.read")
        {
            path += op.tool_name == "orders.note" ? "/notes" : "/refund";
            var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(op.frozen_payload)!;
            fields.Remove("order_id");
            body = Canon.Json(fields);
        }
        using var req = new HttpRequestMessage(body == "" ? HttpMethod.Get : HttpMethod.Post, path);
        var end = DateTime.UtcNow.AddSeconds(30);
        if (job != null && !lookup && job.send_deadline < end) end = job.send_deadline;
        var jwt = new JwtSecurityToken("gateway", "mock-orders", expires: end, signingCredentials: signer);
        foreach (var p in new Dictionary<string, string>
        {
            ["method"] = req.Method.Method,
            ["path"] = path,
            ["branch"] = branch,
            ["department"] = dept,
            ["key"] = job?.downstream_key.ToString() ?? "",
            ["ticket"] = ticket?.ticket_id.ToString() ?? "",
            ["reviewer"] = ticket?.reviewer_id?.ToString() ?? "",
            ["approver"] = ticket?.approver_id?.ToString() ?? "",
            ["user"] = op?.requested_by_user_id.ToString() ?? "",
            ["version"] = op?.resource_version.ToString() ?? "",
            ["hash"] = op?.envelope_mac ?? "",
            ["digest"] = Canon.Hash(body)
        }) jwt.Payload[p.Key] = p.Value;
        req.Headers.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        req.Headers.Add("X-Branch", branch);
        req.Headers.Add("X-Department", dept);
        req.Headers.Add("X-Trace-Id", trace.ToString());
        if (job != null)
        {
            req.Headers.Add("Idempotency-Key", job.downstream_key.ToString());
            req.Headers.Add("If-Match", $"\"{op!.resource_version}\"");
        }
        if (body != "") req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(req);
        var text = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, JsonSerializer.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(text) ? "{}" : text));
    }
}
