using System.Text.Json.Nodes;
using ServiceLib.Enums;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopTroubleshooterTests
{
    [Fact]
    public void SeparatesObservedCoreFromEligibleNextRouteAndMakesNoActiveClaims()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanInspectTroubleshooting);
        var eligible = new DesktopModuleCapability(EConfigType.VLESS, ECoreType.Xray, false, false);
        var scenarios = new (DesktopModuleCapability Route, DesktopNextRouteFinding Expected)[]
        {
            (eligible, DesktopNextRouteFinding.ManagedFiltersEligible),
            (eligible with { ProfileType = null }, DesktopNextRouteFinding.NoProfile),
            (eligible with { ProfileType = EConfigType.Custom }, DesktopNextRouteFinding.OwnConfiguration),
            (eligible with { UsesFullTemplate = true }, DesktopNextRouteFinding.OwnConfiguration),
            (eligible with { ManagedElsewhere = true }, DesktopNextRouteFinding.ManagedElsewhere),
            (eligible with { ProfileType = EConfigType.ProxyChain }, DesktopNextRouteFinding.ManagedElsewhere),
            (eligible with { Core = null }, DesktopNextRouteFinding.CoreNotQualified),
            (eligible with { Tun = true, TunPermission = false }, DesktopNextRouteFinding.TunPermissionMissing),
            (eligible with { Unknown = true }, DesktopNextRouteFinding.Unverified),
        };
        foreach (var (route, expected) in scenarios)
        {
            var actual = manager.InspectTroubleshooting(route, () => DesktopPrimaryLifecycle.ObservedExitAfterReady);
            Assert.Equal(new DesktopTroubleshootingSnapshot(DesktopPrimaryLifecycle.ObservedExitAfterReady, expected), actual);
        }

        Assert.Empty(manager.ReadHealth());
        Assert.Empty(manager.ReadRecentRouteChecks());
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.Troubleshooter, true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectsWrongPlatformOrUnqualifiedLocalEvidenceBeforeReadingRuntime(bool invalidMetadata)
    {
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var supporting = catalog["modules"]!.AsArray().Single(m => m?["id"]?.GetValue<string>() == "troubleshooter")!;
        if (invalidMetadata)
            supporting["support"]![0]!["capabilities"] = new JsonArray(JsonValue.Create("explicit_module_action"));
        var manager = new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System);
        var route = new DesktopModuleCapability(null, null, false, false, Platform: invalidMetadata ? "windows" : "android");
        Assert.Null(manager.InspectTroubleshooting(route, () => throw new InvalidOperationException("unexpected runtime read")));
    }
}
