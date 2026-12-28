using System.Text.Json;
using System.Text.RegularExpressions;
using Gateway.Application;
using Gateway.Domain;
using System.Net.Http.Json;
namespace Gateway.Infrastructure;
public class MockProvider : ILlmProvider
{
    public Task<Completion> Chat(Usage u, JsonElement messages)
    {
        var last = messages.EnumerateArray().Last().Str("content", 32000);
        var id = Regex.Match(last, @"ORD-[0-9]+").Value;
        var amount = Regex.Match(last, @"\b[1-9][0-9]{4,8}\b").Value;
        var caseId = Regex.Match(last, @"[0-9a-f-]{36}").Value;
        var calls = new List<object>();
        if (id != "" && amount != "" && Guid.TryParse(caseId, out var case_id))
            calls.Add(new { tool_name = "orders.refund", args = new { order_id = id, case_id, amount = long.Parse(amount), currency = "VND", reason_code = "RETURN" } });
        else if (id != "" && last.Contains("note:", StringComparison.OrdinalIgnoreCase))
            calls.Add(new { tool_name = "orders.note", args = new { order_id = id, text = last[(last.IndexOf(':') + 1)..].Trim() } });
        else if (id != "") calls.Add(new { tool_name = "orders.read", args = new { order_id = id } });
        var message = JsonSerializer.SerializeToElement(new { role = "assistant", content = calls.Count == 0 ? "Cần mã đơn hàng." : "", tool_calls = calls });
        return Task.FromResult(new Completion(message, u.input_bound, Math.Min(u.output_limit, 64), u.usage_id.ToString()));
    }
}
// Fixed internal adapter contract. The adapter must enforce both token ceilings, including any hidden tokens.
public class HttpProvider : ILlmProvider
{
    readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
    public async Task<Completion> Chat(Usage u, JsonElement messages)
    {
        var endpoint = new Uri(Store.Env("LLM_ENDPOINT"));
        if (endpoint.Scheme != "https") throw new Fault(503, "HTTPS_REQUIRED");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.Authorization = new("Bearer", Store.Env("LLM_SECRET"));
        request.Headers.Add("Idempotency-Key", u.usage_id.ToString());
        request.Content = JsonContent.Create(new { messages, u.model, u.input_bound, u.output_limit });
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var completion = await response.Content.ReadFromJsonAsync<Completion>() ?? throw new JsonException();
        if (completion.Input < 0 || completion.Output < 0 || completion.Message.ValueKind != JsonValueKind.Object) throw new JsonException();
        return completion;
    }
}
