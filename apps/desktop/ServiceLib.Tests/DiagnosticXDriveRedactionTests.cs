using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class DiagnosticXDriveRedactionTests
{
    [Fact]
    public void RemovesMultilineXDriveObjectAndStandaloneSecretArrays()
    {
        var sample = """
            before {"xdriveSettings":{
              "remoteFolder":"fixture-folder",
              "secrets":["fixture-client","fixture-secret","fixture-refresh"],
              "template":{"headers":{"X-Key":"fixture-template-token"}, "nested":[{"marker":"braces } ] and escaped \" quotes"}]}
            },"after":"visible"}
            {"SeCrEtS":["fixture-array [ ] } \" marker", "fixture-array-two"], "next":"retained"}
            """;
        var safe = DiagnosticArchive.Redact(sample);
        foreach (var marker in new[] { "fixture-folder", "fixture-client", "fixture-secret", "fixture-refresh",
            "fixture-template-token", "fixture-array", "fixture-array-two" })
            Assert.DoesNotContain(marker, safe);
        Assert.Contains("before", safe);
        Assert.Contains("\"after\":\"visible\"", safe);
        Assert.Contains("\"next\":\"retained\"", safe);
    }

    [Theory]
    [InlineData("""before "{\"secrets\":[\"fixture-escaped\"],\"next\":\"retained\"}" after""")]
    [InlineData("""before "{\u0022secrets\u0022:[\u0022fixture-escaped\u0022],\u0022next\u0022:\u0022retained\u0022}" after""")]
    public void RemovesCredentialsFromAnEmbeddedJsonString(string sample)
    {
        var safe = DiagnosticArchive.Redact(sample);
        Assert.DoesNotContain("fixture-escaped", safe);
        Assert.Contains("[redacted]", safe);
        Assert.Contains("retained", safe);
        Assert.EndsWith(" after", safe);
    }

    [Theory]
    [InlineData("""before {"secrets":["fixture-truncated""")]
    [InlineData("""before {"xdriveSettings":{"template":[{"key":"fixture-truncated"}]""")]
    [InlineData("""before {"secrets":["fixture-truncated"}] message fragment""")]
    public void TruncatedOrMalformedContainersFailClosed(string sample)
    {
        var safe = DiagnosticArchive.Redact(sample);
        Assert.StartsWith("before", safe);
        Assert.DoesNotContain("fixture-truncated", safe);
        Assert.EndsWith("\"[redacted]\"", safe);
    }
}
