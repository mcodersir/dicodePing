using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Models.Entities;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

public sealed class IranRoutingSavedPolicyTests
{
    [Fact]
    public void ReportsLiteralEntriesFromTheExistingShippedPolicyWithoutMutatingIt()
    {
        var stored = new RoutingItem
        {
            IsActive = true, Enabled = true,
            RuleSet = EmbedUtils.GetEmbedText(Global.CustomRoutingFileName + "white_iran"),
        };
        var original = stored.RuleSet;
        Assert.Equal(DesktopIranSavedSelection.RegionalDirectEntries, DesktopIranRoutingSavedPolicy.Inspect([stored]));
        Assert.Equal(original, stored.RuleSet);
        Assert.True(stored.IsActive);
    }

    [Fact]
    public void NoSelectedRowOrAnAmbiguousSelectionNeverClaimsDirectEntries()
    {
        var selected = Item();
        Assert.Equal(DesktopIranSavedSelection.NoUniqueSelection, DesktopIranRoutingSavedPolicy.Inspect([]));
        Assert.Equal(DesktopIranSavedSelection.NoUniqueSelection, DesktopIranRoutingSavedPolicy.Inspect([selected, Item()]));
        selected.IsActive = false;
        Assert.Equal(DesktopIranSavedSelection.NoUniqueSelection, DesktopIranRoutingSavedPolicy.Inspect([selected]));
        selected.IsActive = true;
        selected.Enabled = false;
        Assert.Equal(DesktopIranSavedSelection.NoUniqueSelection, DesktopIranRoutingSavedPolicy.Inspect([selected]));
    }

    [Fact]
    public void DisabledFilteredDnsAndWrongOutboundRowsDoNotQualify()
    {
        foreach (var exclude in new Action<RulesItem>[] {
            r => r.Enabled = false, r => r.Port = "443", r => r.Network = "udp",
            r => r.RuleType = ERuleType.DNS, r => r.InboundTag = ["restricted"],
            r => r.OutboundTag = Global.BlockTag, r => r.Process = ["app"],
            r => r.Protocol = ["http"] })
        {
            var row = Iran();
            exclude(row);
            Assert.Equal(DesktopIranSavedSelection.NoUnconditionalRegionalDirectEntries,
                DesktopIranRoutingSavedPolicy.Inspect([Item(row)]));
        }
    }

    [Fact]
    public void PartialSelectorsAndInvalidOrOversizedRulesAreDistinguished()
    {
        var partial = Iran();
        partial.Ip = null;
        Assert.Equal(DesktopIranSavedSelection.PartialRegionalDirectEntries,
            DesktopIranRoutingSavedPolicy.Inspect([Item(partial)]));
        var stored = Item();
        stored.RuleSet = "{invalid";
        Assert.Equal(DesktopIranSavedSelection.Unavailable, DesktopIranRoutingSavedPolicy.Inspect([stored]));
        stored.RuleSet = new string(' ', 128 * 1024 + 1);
        Assert.Equal(DesktopIranSavedSelection.Unavailable, DesktopIranRoutingSavedPolicy.Inspect([stored]));
    }

    private static RoutingItem Item(params RulesItem[] rows) =>
        new() { IsActive = true, Enabled = true, RuleSet = JsonUtils.Serialize(rows) };

    private static RulesItem Iran() => new()
    {
        OutboundTag = Global.DirectTag, Enabled = true,
        Domain = ["domain:ir", "geosite:category-ir"], Ip = ["geoip:ir"],
    };
}
