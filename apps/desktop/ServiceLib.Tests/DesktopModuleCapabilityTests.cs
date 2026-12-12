using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModuleCapabilityTests
{
    [Theory]
    [InlineData(null, null, false, false, false, DesktopModuleCompatibility.NoSelection)]
    [InlineData(EConfigType.Custom, ECoreType.Xray, false, false, false, DesktopModuleCompatibility.ImportedJson)]
    [InlineData(EConfigType.Outbound, ECoreType.Xray, true, false, false, DesktopModuleCompatibility.ImportedJson)]
    [InlineData(EConfigType.VLESS, ECoreType.Xray, false, true, false, DesktopModuleCompatibility.ImportedJson)]
    [InlineData(EConfigType.ProxyChain, ECoreType.Xray, false, false, false, DesktopModuleCompatibility.Supported)]
    [InlineData(EConfigType.PolicyGroup, ECoreType.sing_box, true, false, false, DesktopModuleCompatibility.Supported)]
    [InlineData(EConfigType.TUIC, ECoreType.Xray, false, false, false, DesktopModuleCompatibility.OtherCore)]
    [InlineData(EConfigType.VLESS, ECoreType.mihomo, false, false, false, DesktopModuleCompatibility.OtherCore)]
    [InlineData(EConfigType.VLESS, ECoreType.Xray, false, false, true, DesktopModuleCompatibility.UnknownContext)]
    [InlineData(EConfigType.SOCKS, ECoreType.Xray, false, false, false, DesktopModuleCompatibility.Supported)]
    [InlineData(EConfigType.VLESS, ECoreType.sing_box, true, false, false, DesktopModuleCompatibility.Supported)]
    public void ReasonsNeverMapAnUnqualifiedRouteToManaged(EConfigType? kind, ECoreType? core, bool tun, bool template, bool unknown, DesktopModuleCompatibility reason)
    {
        var context = new DesktopModuleCapability(kind, core, tun, template, unknown);
        Assert.Equal(reason, context.Evaluate(DesktopConnectionModule.Advertising));
        Assert.Equal(reason, context.Evaluate(DesktopConnectionModule.Tracking));
        Assert.Equal(reason == DesktopModuleCompatibility.Supported ? DesktopModuleCompatibility.NextConnection : reason,
            context.Evaluate(DesktopConnectionModule.RouteCheck));
        Assert.Equal(reason == DesktopModuleCompatibility.Supported && tun ? DesktopModuleCompatibility.AlreadyEnforced : reason,
            context.Evaluate(DesktopConnectionModule.Udp443));
    }

    [Fact]
    public void ManagedElsewhereStillMapsToComplexRoute()
    {
        var context = new DesktopModuleCapability(EConfigType.VLESS, ECoreType.Xray, false, false, ManagedElsewhere: true);
        Assert.Equal(DesktopModuleCompatibility.ComplexRoute, context.Evaluate(DesktopConnectionModule.Advertising));
    }
}
