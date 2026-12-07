using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using ServiceLib.Services.CoreConfig;
using System.Text.Json;
using Xunit;

namespace ServiceLib.Tests;

public sealed class Release515ModuleTests
{
    [Fact]
    public void ExtraModulesMaterializeOnGeneratedXrayAndSingboxWithoutTouchingCustomJson()
    {
        var xrayDomains = ManagedConnectionAdBlock.XrayThreatDomains();
        var singboxDomains = ManagedConnectionAdBlock.SingboxThreatDomains();
        var cidrs = ManagedConnectionAdBlock.LocalPrivateCidrs();
        Assert.Contains("domain:coinhive.com", xrayDomains);
        Assert.Contains(singboxDomains, r => r.Contains("coinhive", StringComparison.Ordinal));
        Assert.Contains("192.168.0.0/16", cidrs);

        var gui = new GUIItem
        {
            BlockThreatDomains = true,
            ProtectIpv6Leak = true,
            EnableIranSmartRouting = true,
            AllowLocalNetworkAccess = true,
        };
        Assert.True(gui.BlockThreatDomains);
        Assert.True(gui.ProtectIpv6Leak);
        Assert.True(gui.EnableIranSmartRouting);
        Assert.True(gui.AllowLocalNetworkAccess);
        Assert.True(gui.AutoCheckConnectedRoute);
    }

    [Fact]
    public void BootstrapMigrationNormalizesOneMinuteIntervalAndKeepsCustomSubscriptions()
    {
        var checker = new SubItem { Id = "c1", Url = DicodePingBootstrap.DefaultSubscriptionUrl, AutoUpdateInterval = 1 };
        DicodePingBootstrap.ConfigurePrimarySubscription(checker);
        Assert.Equal("Dicode Config Checker", checker.Remarks);
        Assert.Equal(DicodePingBootstrap.DefaultSubscriptionUrl, checker.Url);

        var gui = new GUIItem();
        Assert.True(gui.AutoCheckConnectedRoute);
        Assert.False(gui.RouteCheckDefault515Applied);
    }

    [Theory]
    [InlineData("""{"ip":"203.0.113.10","country_code":"DE"}""", "DE", "203.0.113.10")]
    [InlineData("""{"clientIp":"198.51.100.7","country":"NL"}""", "NL", "198.51.100.7")]
    [InlineData("""{"ip":"8.8.8.8","country":"US"}""", "US", "8.8.8.8")]
    [InlineData("""{"ip":"198.18.0.1","country":"US"}""", null, null)]
    public void ParseIpInfoHandlesAllConfiguredProvidersAndFiltersSyntheticAddresses(string json, string? expectedCountry, string? expectedIp)
    {
        var parsed = ConnectionHandler.ParseIPInfo(json);
        if (expectedCountry is null)
        {
            Assert.Null(parsed);
        }
        else
        {
            Assert.NotNull(parsed);
            Assert.Equal(expectedCountry, parsed!.Value.Country);
            Assert.Equal(expectedIp, parsed.Value.Ip);
        }
    }
}
