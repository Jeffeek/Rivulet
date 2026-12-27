using System.Net;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorParsingTests
{
    [
        Theory,
        InlineData("GET /a, /b;c\n/d e", new[] { "/a", "/b", "/c", "/d", "/e" }),
        InlineData("get /x", new[] { "/x" }),
        InlineData("http://example.com/api/1?q=2 HTTPS://host/b", new[] { "/api/1", "/b" }),
        InlineData("/items/9..11", new[] { "/items/9", "/items/10", "/items/11" }),
        InlineData("/items/5..3", new[] { "/items/5..3" }),
        InlineData("/items/1..", new[] { "/items/1.." }),
        InlineData("/a..3", new[] { "/a..3" }),
        InlineData("/a/1..b", new[] { "/a/1..b" }),
        InlineData("..3", new[] { "/..3" })
    ]
    public void ParseEndpointPaths_Input_ReturnsPaths(string input, string[] expected) =>
        DemoExecutor.ParseEndpointPaths(input).ShouldBe(expected);

    [
        Theory,
        InlineData(null),
        InlineData("   "),
        InlineData(" , ; ")
    ]
    public void ParseEndpointPaths_NoTokens_ReturnsDefaultEndpoints(string? input) =>
        DemoExecutor.ParseEndpointPaths(input).ShouldBe(Enumerable.Range(1, 6).Select(static i => $"/items/{i}"));

    [Fact]
    public void ParseStatusTokens_MixedSeparatorsAndClasses_AreNormalized() =>
        DemoExecutor.ParseStatusTokens("408,5XX; 4xx  429").ShouldBe(["408", "5xx", "4xx", "429"]);

    [Fact]
    public void ParseStatusTokens_Null_IsEmpty() => DemoExecutor.ParseStatusTokens(null).ShouldBeEmpty();

    [
        Theory,
        InlineData("408, 429", 2, 408, 429),
        InlineData("5xx", 100, 500, 599),
        InlineData("4XX", 100, 400, 499),
        InlineData("408, 429, 5xx", 102, 408, 599),
        InlineData("100;599;99;600;abc", 2, 100, 599),
        InlineData("500", 1, 500, 500),
        InlineData("400", 1, 400, 400)
    ]
    public void ParseStatusCodes_Input_ReturnsCodes(
        string input,
        int count,
        int min,
        int max
    )
    {
        var codes = DemoExecutor.ParseStatusCodes(input);

        codes.Count.ShouldBe(count);
        ((int)codes.Min()).ShouldBe(min);
        ((int)codes.Max()).ShouldBe(max);
    }

    [
        Theory,
        InlineData(null),
        InlineData(""),
        InlineData("nope, 9999")
    ]
    public void ParseStatusCodes_NothingValid_DefaultsToServiceUnavailable(string? input) =>
        DemoExecutor.ParseStatusCodes(input).ShouldBe([HttpStatusCode.ServiceUnavailable]);

    [Fact]
    public void ParseEndpointPaths_RangeWithoutLeadingSlash_IsRooted() =>
        DemoExecutor.ParseEndpointPaths("items/1..2").ShouldBe(["/items/1", "/items/2"]);
}
