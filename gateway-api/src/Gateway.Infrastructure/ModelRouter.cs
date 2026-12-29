using Gateway.Application;
using Gateway.Domain;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography.X509Certificates;

namespace Gateway.Infrastructure;

public record RouteModel(string Backend, string Model, long Input, long Output, ILlmProvider Provider);

public sealed class ModelRouter
{
    readonly MockProvider mock = new();
    readonly HttpProvider adapter = new();
    readonly JsonChatProvider json = new();
    public RouteModel Fast { get; }
    public RouteModel Reason { get; }
    public ModelRouter() { Fast = Setup("FAST", true); Reason = Setup("REASON", false); }
    RouteModel Setup(string prefix, bool fast)
    {
        string? Read(string k) => Environment.GetEnvironmentVariable(prefix + "_" + k) is { Length: > 0 } v ? v : null;
        var backend = Read("BACKEND") ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LLM_ENDPOINT")) ? "mock" : "adapter");
        if (backend == "mock") return new(backend, fast ? "mock-fast-v1" : "mock-reason-v1", fast ? 100 : 1000, fast ? 400 : 4000, mock);
        if (backend == "ollama") return new(backend, Read("MODEL") ?? "qwen2.5:1.5b", 0, 0, json);
        if (backend is not ("adapter" or "compatible")) throw new InvalidOperationException("Unknown model backend");
        long Rate(string name, long fallback) => Read(name) is string v && long.TryParse(v, out long n) && n is >= 0 and <= 100000000 ? n :
            backend == "adapter" ? fallback : throw new InvalidOperationException("Missing provider rate " + name);
        if (backend == "compatible" && (!Store.Env("CHAT_URL").StartsWith("https://") || string.IsNullOrEmpty(Store.Env("CHAT_SECRET")))) throw new InvalidOperationException("Configure HTTPS chat endpoint");
        return new(backend, Read("MODEL") ?? (backend == "adapter" ? (fast ? "mock-fast-v1" : "mock-reason-v1") : throw new InvalidOperationException("Missing model")),
            Rate("INPUT_RATE", fast ? 100 : 1000), Rate("OUTPUT_RATE", fast ? 400 : 4000), backend == "adapter" ? adapter : json);
    }
    public RouteModel Get(string tier) => tier switch { "cheap_fast" => Fast, "reasoning" => Reason, _ => throw new Fault(400, "INVALID_TIER") };
}

public sealed class JsonChatProvider : ILlmProvider
{
    static SocketsHttpHandler Transport()
    {
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (Environment.GetEnvironmentVariable("CHAT_CA_FILE") is { Length: > 0 } file)
        {
            var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust };
            policy.CustomTrustStore.Add(X509Certificate2.CreateFromPem(File.ReadAllText(file)));
            handler.SslOptions.CertificateChainPolicy = policy;
        }
        return handler;
    }
    readonly HttpClient client = new(Transport())
    { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 262144 };
    const string Instructions = """
        You assist order operators. Return one JSON object only. For a request to read an order return {"action":"read","order_id":"ORD-1001"} using the actual ID.
        For an explicit note use {"action":"note","order_id":"ORD-...","text":"..."}. For an explicit refund with all details use
        {"action":"refund","order_id":"ORD-...","case_id":"uuid","amount":300000,"reason_code":"RETURN"}. Never invent IDs or amounts.
        For a question or missing data use {"action":"answer","content":"your answer in the user's language"}. Do not claim an action has executed.
        """;
    public async Task<Completion> Chat(Usage u, JsonElement input)
    {
        bool local = u.provider == "ollama";
        var url = local ? (Environment.GetEnvironmentVariable("OLLAMA_URL") is { Length: > 0 } v ? v : "http://127.0.0.1:11434/api/chat") : Store.Env("CHAT_URL");
        if (local && url is not ("http://127.0.0.1:11434/api/chat" or "http://host.docker.internal:11434/api/chat" or "http://ollama:11434/api/chat")) throw new Fault(500, "OLLAMA_HOST");
        var messages = new List<object> { new { role = "system", content = Instructions } };
        messages.AddRange(input.EnumerateArray().Cast<object>());
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("Idempotency-Key", u.usage_id.ToString());
        if (!local) req.Headers.Authorization = new("Bearer", Store.Env("CHAT_SECRET"));
        req.Content = local ? JsonContent.Create(new { model = u.model, messages, stream = false, format = "json", keep_alive = 0, options = new { temperature = 0, num_predict = u.output_limit, num_ctx = 8192 } })
            : JsonContent.Create(new { model = u.model, messages, stream = false, max_tokens = u.output_limit, response_format = new { type = "json_object" } });
        // Gateways that require a Content-Length header cannot accept chunked JSON.
        await req.Content.LoadIntoBufferAsync(131072);
        using var response = await client.SendAsync(req);
        response.EnsureSuccessStatusCode();
        try
        {
            var root = await response.Content.ReadFromJsonAsync<JsonElement>();
            var text = (local ? root.GetProperty("message") : root.GetProperty("choices")[0].GetProperty("message")).Str("content", 32000);
            var data = local ? root : root.GetProperty("usage");
            int count = data.GetProperty(local ? "prompt_eval_count" : "prompt_tokens").GetInt32();
            int output = data.GetProperty(local ? "eval_count" : "completion_tokens").GetInt32();
            if (count is < 0 or > 1000000 || output is < 0 or > 1000000) throw new JsonException();
            JsonElement message;
            try { message = Proposal(text, input.EnumerateArray().Last().Str("content", 32000)); }
            catch (Exception e) when (e is JsonException or Fault or InvalidOperationException or KeyNotFoundException)
            {
                message = JsonSerializer.SerializeToElement(new { role = "assistant", content = "Đề xuất không hợp lệ. Hãy ghi rõ mã đơn và thao tác.", tool_calls = Array.Empty<object>() });
            }
            return new(message, count, output, local ? u.usage_id.ToString() : root.Str("id", 256));
        }
        catch (Exception e) when (e is KeyNotFoundException or FormatException or InvalidOperationException or ArgumentOutOfRangeException or IndexOutOfRangeException) { throw new JsonException("Bad chat response", e); }
    }
    static JsonElement Proposal(string text, string prompt)
    {
        var j = JsonSerializer.Deserialize<JsonElement>(text);
        Canon.Write(j);
        var action = j.Str("action");
        if (action == "answer") return JsonSerializer.SerializeToElement(new { role = "assistant", content = j.Str("content", 12000), tool_calls = Array.Empty<object>() });
        var order_id = j.Str("order_id");
        if (!System.Text.RegularExpressions.Regex.Matches(prompt, @"\bORD-[0-9]+\b").Any(m => m.Value == order_id)) throw new JsonException();
        var tool_name = "orders." + action;
        object fields = action switch
        {
            "read" => new { order_id },
            "note" => new { order_id, text = j.Str("text", 500) },
            "refund" => new { order_id, case_id = j.Str("case_id"), amount = j.Num("amount"), currency = "VND", reason_code = j.Str("reason_code") },
            _ => throw new JsonException()
        };
        var args = JsonSerializer.SerializeToElement(fields);
        Risk.Validate(tool_name, args);
        if (action == "refund" && (!prompt.Contains(j.Str("case_id")) || !System.Text.RegularExpressions.Regex.Matches(prompt, @"\b\d+\b").Any(m => m.Value == j.Num("amount").ToString()))) throw new JsonException();
        return JsonSerializer.SerializeToElement(new { role = "assistant", content = "", tool_calls = new[] { new { tool_name, args } } });
    }
}
