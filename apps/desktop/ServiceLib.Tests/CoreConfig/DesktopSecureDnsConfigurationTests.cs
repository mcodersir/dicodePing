using System.Text.Json.Nodes;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

public sealed class DesktopSecureDnsConfigurationTests
{
    [Theory]
    [InlineData(ECoreType.Xray, DesktopEncryptedDnsFormats.Https)]
    [InlineData(ECoreType.sing_box, DesktopEncryptedDnsFormats.Https | DesktopEncryptedDnsFormats.Tls |
        DesktopEncryptedDnsFormats.Quic | DesktopEncryptedDnsFormats.Http3)]
    public void ReportsActualSimpleGeneratorFieldsAndPreservesSelectedHosts(ECoreType core, DesktopEncryptedDnsFormats expected)
    {
        const string https = "https://resolver-one.invalid/dns-query";
        const string bootstrap = "192.0.2.53";
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.SimpleDNSItem.DirectDNS = "192.0.2.52";
        config.SimpleDNSItem.BootstrapDNS = bootstrap;
        config.SimpleDNSItem.RemoteDNS = core == ECoreType.Xray ? https :
            https + ",tls://resolver-two.invalid,quic://resolver-three.invalid,h3://resolver-four.invalid/dns-query";
        var savedRemote = config.SimpleDNSItem.RemoteDNS;
        var ctx = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(core), core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var result = core == ECoreType.Xray
            ? new CoreConfigV2rayService(ctx).GenerateClientConfigContent()
            : new CoreConfigSingboxService(ctx).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var rendered = Assert.IsType<string>(result.Data);
        Assert.Contains("resolver-one.invalid", rendered, StringComparison.Ordinal);
        Assert.Contains(bootstrap, rendered, StringComparison.Ordinal);
        var summary = DesktopSecureDnsSessionReceipt<object>.Inspect(core, rendered);
        Assert.Equal(new DesktopDnsGenerationSummary(expected, true), summary);
        Assert.Equal(savedRemote, config.SimpleDNSItem.RemoteDNS);
        Assert.Equal(bootstrap, config.SimpleDNSItem.BootstrapDNS);
        Assert.DoesNotContain("resolver-", summary.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.", summary.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsSchemeLikeStringsAndMalformedOrInsecureTypedEntries()
    {
        const string stringValues = """
            {"dns":{"servers":["h2c://not-tls.invalid/dns-query","https+local://outside-scope.invalid/dns-query",
              {"address":"https://name:password@ignored.invalid/dns-query"},
              {"address":"dns.https.example.invalid","tag":"https"}]}}
            """;
        const string objects = """
            {"dns":{"servers":[{"type":"https","server":"https://invalid.invalid"},
              {"type":"https","server":"resolver.invalid","path":"not-a-path"},
              {"type":"tls","server":"resolver.invalid","tls":{"insecure":true}},
              {"type":"h3","server":"resolver.invalid","server_port":65536}]}}
            """;
        Assert.Equal(new DesktopDnsGenerationSummary(default, true),
            DesktopSecureDnsSessionReceipt<object>.Inspect(ECoreType.Xray, stringValues));
        Assert.Equal(new DesktopDnsGenerationSummary(default, true),
            DesktopSecureDnsSessionReceipt<object>.Inspect(ECoreType.sing_box, objects));
        Assert.Null(DesktopSecureDnsSessionReceipt<object>.Inspect(ECoreType.Xray, "malformed"));
        Assert.Null(DesktopSecureDnsSessionReceipt<object>.Inspect(ECoreType.Xray, new string('x', 1024 * 1024 + 1)));
    }

    [Fact]
    public void ReceiptRequiresQualifiedCurrentOwnerSessionAndIdenticalOutput()
    {
        const string result = """{"dns":{"servers":["https://synthetic.invalid/dns-query"]}}""";
        var config = new Config { IndexId = "synthetic-route" };
        var prepared = new DesktopPreparedPrimaryConfig(config.ReadActiveSelection(), ECoreType.Xray, []);
        var owner = new object();
        var summary = new DesktopDnsGenerationSummary(DesktopEncryptedDnsFormats.Https, false);
        var active = DesktopSecureDnsSessionReceipt<object>.Capture(owner, 5, prepared, result, result, config);
        Assert.NotNull(active);
        Assert.Equal(summary, active.Read(owner, 5, true, config));
        Assert.Null(active.Read(owner, 6, true, config));
        Assert.Null(active.Read(new object(), 5, true, config));
        Assert.Null(active.Read(owner, 5, false, config));
        Assert.Null(DesktopSecureDnsSessionReceipt<object>.Capture(owner, 5, prepared, result, "{}", config));
        config.IndexId = "other";
        config.IndexId = "synthetic-route";
        Assert.Null(active.Read(owner, 5, true, config));
    }

    [Fact]
    public void OnlyDesktopExactLocalMetadataOpensTheEditor()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanOpenSecureDns);
        Assert.Equal(DesktopModuleCompatibility.UnknownContext,
            manager.Resolve(DesktopConnectionModule.SecureDns, new(null, null, false, false, Platform: "android")));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.SecureDns, true));
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var entry = catalog["modules"]!.AsArray().Single(m => m?["id"]?.GetValue<string>() == "secure_dns")!;
        entry["activation"] = "automatic";
        Assert.False(new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System).CanOpenSecureDns);
    }
}
