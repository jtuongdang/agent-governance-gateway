using Gateway.Domain;
using System.Text.Json;
using Xunit;
namespace Gateway.UnitTests;

public class RiskTests
{
    [Theory]
    [InlineData(499999, 0, "ALLOW")]
    [InlineData(500000, 0, "ALLOW")]
    [InlineData(500001, 0, "REQUIRE_APPROVAL")]
    [InlineData(300000, 250000, "REQUIRE_APPROVAL")]
    [InlineData(1000000, 0, "REQUIRE_APPROVAL")]
    [InlineData(1000001, 0, "DENY")]
    [InlineData(500000, 800000, "DENY")]
    public void EnforceFloorEvenWhenRulesAreTooPermissive(long amount, long prior, string expected)
    {
        var actor = new Actor(new Person { role = "Manager" }, new Agent(), DateTime.MaxValue, false);
        var args = JsonSerializer.SerializeToElement(new { amount });
        var order = JsonSerializer.SerializeToElement(new { branch = "HCM", department = "Sales", status = "PAID", paid_amount = 1200000, refunded_amount = prior });
        const string tool = "orders.refund";
        var allow = new Policy
        {
            decision = "ALLOW",
            enabled = true,
            tool_name = tool,
            priority = 100,
            predicate = Canon.Json(new { field = "user.role", op = "eq", value = "Manager" })
        };
        var deny = new Policy
        {
            decision = "DENY",
            enabled = true,
            tool_name = tool,
            priority = 400,
            predicate = Canon.Json(new { field = "args.amount", op = "gt", value = 1000000 })
        };
        Assert.Equal(expected, Risk.Evaluate(actor, tool, args, order, [allow, deny]).Code);
        Assert.Equal("DENY", Risk.Evaluate(actor, tool, args, order, []).Code);
    }
    [Theory]
    [InlineData("{\"amount\":1.0}")]
    [InlineData("{\"amount\":1e6}")]
    [InlineData("{\"x\":1,\"\\u0078\":2}")]
    [InlineData("{\"x\":9007199254740992}")]
    public void RejectAmbiguousEncoding(string raw) => Assert.Throws<Fault>(() => Canon.Write(JsonSerializer.Deserialize<JsonElement>(raw)));
    [Fact]
    public void SortRecursivelyKeepArrayOrderAndUnicode()
    {
        Assert.Equal("{\"a\":[2,1],\"b\":{\"a\":\"ế\",\"z\":0}}", Canon.Json(new { b = new { z = 0, a = "ế" }, a = new[] { 2, 1 } }));
        Assert.NotEqual(Canon.Json("é"), Canon.Json("e\u0301"));
    }
    [Fact]
    public void RoundEachPriceUp() => Assert.Equal(2, Cost.Total(new Usage { input_rate = 1, output_rate = 1 }, 1, 1));
}
