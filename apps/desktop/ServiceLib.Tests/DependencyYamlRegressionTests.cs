using Xunit;

namespace ServiceLib.Tests;

public class DependencyYamlRegressionTests
{
    [Fact]
    public void NormalClashYamlImportResolvesMergeKeysAndRoundTripsRules()
    {
        const string input = """
            defaults: &common
              type: socks5
              server: example.test
              port: 1080
            proxies:
              - <<: *common
                name: fixture
            rules:
              - MATCH,fixture
            """;

        var normalized = YamlUtils.PreprocessYaml(input);
        Assert.NotNull(normalized);
        var parsed = YamlUtils.FromYaml<Dictionary<string, object>>(normalized);
        var proxy = Assert.IsType<Dictionary<object, object>>(Assert.Single(Assert.IsType<List<object>>(parsed["proxies"])));
        Assert.Equal("fixture", proxy["name"]?.ToString());
        Assert.Equal("socks5", proxy["type"]?.ToString());
        Assert.Equal("example.test", proxy["server"]?.ToString());
        Assert.Equal("1080", proxy["port"]?.ToString());
        Assert.Equal("MATCH,fixture", Assert.Single(Assert.IsType<List<object>>(parsed["rules"]))?.ToString());
    }

    [Fact]
    public void InvalidYamlIsRejectedWithoutAbortingImport()
    {
        Assert.Null(YamlUtils.PreprocessYaml("proxies: ["));
    }
}
