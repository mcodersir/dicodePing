using ServiceLib.Enums;
using ServiceLib.Models;
using ServiceLib.Services;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxRoutingLeakTests
{
    [Fact]
    public void ManagedFoxIgnoresIranBypassRulesAndIranSmartRouting()
    {
        var irDomainRule = new RulesItem
        {
            Enabled = true,
            OutboundTag = Global.DirectTag,
            Domain = ["geosite:ir", "domain:ir"],
        };
        var irIpRule = new RulesItem
        {
            Enabled = true,
            OutboundTag = Global.DirectTag,
            Ip = ["geoip:ir"],
        };
        var lanRule = new RulesItem
        {
            Enabled = true,
            OutboundTag = Global.DirectTag,
            Ip = ["192.168.0.0/16"],
        };

        Assert.True(DesktopModuleManager.IsFoxIranBypassRule(irDomainRule));
        Assert.True(DesktopModuleManager.IsFoxIranBypassRule(irIpRule));
        Assert.False(DesktopModuleManager.IsFoxIranBypassRule(lanRule));
    }

    [Fact]
    public void ManagedFoxV2rayConfigNeverLeaksIranDirectRulesOrDirectDns()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.EnableIranSmartRouting = true;
        var foxNode = new ProfileItem
        {
            IndexId = "fox-1",
            ConfigType = EConfigType.SOCKS,
            CoreType = ECoreType.Xray,
            Address = Global.Loopback,
            Port = 10808,
        };
        foxNode.SetProtocolExtra(new ProtocolExtraItem { FoxAccountId = Guid.NewGuid().ToString("N"), FoxCountry = "US" });

        var routing = new RoutingItem
        {
            Id = "ir-routing",
            Remarks = "Iran",
            RuleSet = JsonUtils.Serialize(new List<RulesItem>
            {
                new() { Enabled = true, OutboundTag = Global.DirectTag, Domain = ["geosite:ir"] },
                new() { Enabled = true, OutboundTag = Global.DirectTag, Ip = ["geoip:ir"] },
                new() { Enabled = true, OutboundTag = Global.DirectTag },
            }),
        };

        var context = CoreConfigTestFactory.CreateContext(config, foxNode, ECoreType.Xray) with
        {
            RoutingItem = routing,
        };
        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success);
        var json = result.Data?.ToString() ?? "";
        Assert.DoesNotContain("\"geoip:ir\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"geosite:ir\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"domain:ir\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ManagedFoxSingboxConfigNeverLeaksIranDirectRulesOrDirectDns()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.EnableIranSmartRouting = true;
        var foxNode = new ProfileItem
        {
            IndexId = "fox-2",
            ConfigType = EConfigType.SOCKS,
            CoreType = ECoreType.sing_box,
            Address = Global.Loopback,
            Port = 10808,
        };
        foxNode.SetProtocolExtra(new ProtocolExtraItem { FoxAccountId = Guid.NewGuid().ToString("N"), FoxCountry = "DE" });

        var routing = new RoutingItem
        {
            Id = "ir-routing-sb",
            Remarks = "Iran",
            RuleSet = JsonUtils.Serialize(new List<RulesItem>
            {
                new() { Enabled = true, OutboundTag = Global.DirectTag, Domain = ["geosite:ir"] },
                new() { Enabled = true, OutboundTag = Global.DirectTag, Ip = ["geoip:ir"] },
                new() { Enabled = true, OutboundTag = Global.DirectTag },
            }),
        };

        var context = CoreConfigTestFactory.CreateContext(config, foxNode, ECoreType.sing_box) with
        {
            RoutingItem = routing,
        };
        var result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
        Assert.True(result.Success);
        var json = result.Data?.ToString() ?? "";
        Assert.DoesNotContain("\"geoip:ir\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"geosite:ir\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\".ir\"", json, StringComparison.OrdinalIgnoreCase);
    }
}
