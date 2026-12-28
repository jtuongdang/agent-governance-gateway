using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
using System.Globalization;
namespace Gateway.Domain;
public static class Canon
{
    public static string Json(object value) => Write(JsonSerializer.SerializeToElement(value));
    public static string Write(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object => Object(v),
        JsonValueKind.Array => "[" + string.Join(",", v.EnumerateArray().Select(Write)) + "]",
        JsonValueKind.String => Quote(v.GetString()!),
        JsonValueKind.Number when v.TryGetInt64(out long x) && x is >= -9007199254740991 and <= 9007199254740991 => x.ToString(CultureInfo.InvariantCulture),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => "null",
        _ => throw new Fault(400, "INVALID_JSON")
    };
    static string Object(JsonElement v)
    {
        var seen = new HashSet<string>();
        var fields = v.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal);
        return "{" + string.Join(",", fields.Select(p => seen.Add(p.Name) ? Quote(p.Name) + ":" + Write(p.Value) : throw new Fault(400, "DUPLICATE_FIELD"))) + "}";
    }
    static string Quote(string s)
    {
        var b = new StringBuilder("\"");
        foreach (char c in s)
            b.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\b' => "\\b",
                '\f' => "\\f",
                < ' ' => "\\u" + ((int)c).ToString("x4"),
                _ => c.ToString()
            });
        return b.Append('"').ToString();
    }
    public static string Hex(byte[] data) => Convert.ToHexString(data).ToLowerInvariant();
    public static string Hash(string s) => Hex(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    public static string Mac(string secret, string s) => Hex(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(s)));
    public static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    public static string Link(string prev, string json) => Hex(SHA256.HashData([.. Convert.FromHexString(prev), .. Encoding.UTF8.GetBytes(json)]));
    public static void Fields(this JsonElement j, params string[] fields)
    {
        if (j.ValueKind != JsonValueKind.Object || j.EnumerateObject().Count() != fields.Length || fields.Any(k => !j.TryGetProperty(k, out _)))
            throw new Fault(400, "INVALID_FIELDS");
    }
    public static string Str(this JsonElement j, string key, int max = 100)
    {
        if (!j.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.String || v.GetString() is not string s || s.Length > max || string.IsNullOrWhiteSpace(s) || s.Contains('\0'))
            throw new Fault(400, "INVALID_" + key.ToUpperInvariant());
        return s;
    }
    public static long Num(this JsonElement j, string key, long max = 9007199254740991)
    {
        if (!j.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt64(out long n) || n < 1 || n > max)
            throw new Fault(400, "INVALID_NUMBER");
        return n;
    }
}
