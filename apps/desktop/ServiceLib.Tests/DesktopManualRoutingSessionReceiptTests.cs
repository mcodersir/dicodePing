using System.Text.Json.Nodes;
using ServiceLib.Enums;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopManualRoutingSessionReceiptTests
{
    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ExposesOnlyCountsForTheSameRunningOwnerSessionAndSelection(ECoreType core)
    {
        var config = new Config { IndexId = "synthetic-selection" };
        var prepared = new DesktopPreparedPrimaryConfig(config.ReadActiveSelection(), core, []);
        var owner = new object();
        var counts = new DesktopManualRoutingGeneration(5, 3, 2, 4);
        var receipt = DesktopManualRoutingSessionReceipt<object>.Capture(owner, 12, prepared, "{}",
            "{}", counts, config);
        Assert.NotNull(receipt);
        Assert.Equal(new DesktopManualRoutingSummary(5, 3, 2, 4), receipt.Read(owner, 12, true, config));
        Assert.Null(receipt.Read(owner, 12, false, config));
        Assert.Null(receipt.Read(new object(), 12, true, config));
        Assert.Null(receipt.Read(owner, 13, true, config));
        Assert.Null(receipt.Read(owner, 12, true, new Config { IndexId = config.IndexId }));
        config.IndexId = "different-selection";
        config.IndexId = "synthetic-selection";
        Assert.Null(receipt.Read(owner, 12, true, config));
        Assert.Null(DesktopManualRoutingSessionReceipt<object>.Capture(owner, 13, prepared, "{}",
            "{}", counts, config));
    }

    [Fact]
    public void RejectsMismatchedSourceAndInvalidCountsWithoutClaimingExecution()
    {
        var cfg = new Config { IndexId = "synthetic-selection" };
        var prepared = new DesktopPreparedPrimaryConfig(cfg.ReadActiveSelection(), ECoreType.Xray, []);
        var owner = new object();
        var counts = new DesktopManualRoutingGeneration(1, 1, 0, 1);
        Assert.Null(DesktopManualRoutingSessionReceipt<object>.Capture(owner, 1, prepared, "{}", "{ }", counts, cfg));
        Assert.Null(DesktopManualRoutingSessionReceipt<object>.Capture(owner, 1, prepared, "{}", "{}",
            counts with { OutputRules = 0 }, cfg));
        Assert.Null(DesktopManualRoutingSessionReceipt<object>.Capture(owner, 1, prepared, "{}", "{}",
            counts with { OmittedRows = 1 }, cfg));
        Assert.Null(DesktopManualRoutingSessionReceipt<object>.Capture(owner, 1, prepared, "{}", "{}",
            counts with { OutputRules = 513 }, cfg));
        Assert.Equal(new[] { "ConsideredRows", "IncludedRows", "OmittedRows", "OutputRules" },
            typeof(DesktopManualRoutingSummary).GetProperties().Select(p => p.Name).Order());
    }

    [Fact]
    public void CatalogRequiresExactLocalSupportAndDoesNotMakeEditorAPreference()
    {
        var manager = new DesktopModuleManager(ModuleCatalogData514.Json, TimeProvider.System);
        Assert.True(manager.CanOpenManualRouting);
        Assert.Equal(DesktopModuleCompatibility.UnknownContext,
            manager.Resolve(DesktopConnectionModule.ManualRouting, new(null, null, false, false, Platform: "android")));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default, DesktopConnectionModule.ManualRouting, true));
        var catalog = JsonNode.Parse(ModuleCatalogData514.Json)!;
        var entry = catalog["modules"]!.AsArray().Single(m => m?["id"]?.GetValue<string>() == "routing_rules")!;
        entry["activation"] = "automatic";
        Assert.False(new DesktopModuleManager(catalog.ToJsonString(), TimeProvider.System).CanOpenManualRouting);
    }
}
