using System.Text.Json.Nodes;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Models.Entities;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopSmartCoreSelectionTests
{
    [Fact]
    public void ActualResolverKeepsOrdinaryProfileOverridesBeforeCompatibilityAndGlobalDefaults()
    {
        var ordinary = new ProfileItem { ConfigType = EConfigType.VLESS };
        AssertChoice(ordinary, ECoreType.sing_box, ECoreType.sing_box, DesktopCoreSelectionReason.ConfiguredDefault);
        ordinary.Finalmask = "{}";
        AssertChoice(ordinary, ECoreType.sing_box, ECoreType.Xray, DesktopCoreSelectionReason.VlessCompatibility);
        ordinary.CoreType = ECoreType.sing_box;
        AssertChoice(ordinary, ECoreType.Xray, ECoreType.sing_box, DesktopCoreSelectionReason.ProfileChoice);
        var imported = new ProfileItem { ConfigType = EConfigType.Custom, CoreType = ECoreType.mihomo, Finalmask = "{}" };
        AssertChoice(imported, ECoreType.Xray, ECoreType.mihomo, DesktopCoreSelectionReason.ProfileChoice);
    }

    [Fact]
    public void ReportsOnlyQualifiedScopedChoicesAndDoesNotMakeASetting()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanInspectCoreSelection);
        var choice = new DesktopCoreSelection(ECoreType.Xray, DesktopCoreSelectionReason.VlessCompatibility);
        var route = new DesktopModuleCapability(EConfigType.VLESS, choice.Core, false, false, CoreSelection: choice);
        Assert.Equal(choice, manager.InspectCoreSelection(route));
        Assert.Null(manager.InspectCoreSelection(route with { Core = ECoreType.sing_box }));
        Assert.Null(manager.InspectCoreSelection(route with { Platform = "android" }));
        Assert.Null(manager.InspectCoreSelection(route with { Tun = true }));
        Assert.Null(manager.InspectCoreSelection(route with { Unknown = true }));
        Assert.Null(manager.InspectCoreSelection(route with { UsesFullTemplate = true }));
        Assert.Null(manager.InspectCoreSelection(route with { ManagedElsewhere = true }));
        Assert.Null(manager.InspectCoreSelection(route with { ProfileType = EConfigType.Custom }));
        Assert.Null(manager.InspectCoreSelection(route with { ProfileType = EConfigType.ProxyChain }));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.SmartCoreSelection, true));
        Assert.Empty(manager.ReadHealth());
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var item = catalog["modules"]!.AsArray().Single(m => m?["id"]?.GetValue<string>() == "smart_core_selection")!;
        item["activation"] = "automatic";
        Assert.False(new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System).CanInspectCoreSelection);
    }

    private static void AssertChoice(ProfileItem profile, ECoreType preferred, ECoreType expected, DesktopCoreSelectionReason why)
    {
        Assert.Equal(expected, AppManager.ResolveProfileCore(profile, preferred));
        Assert.Equal(new DesktopCoreSelection(expected, why), AppManager.ResolveProfileCoreSelection(profile, preferred));
    }
}
