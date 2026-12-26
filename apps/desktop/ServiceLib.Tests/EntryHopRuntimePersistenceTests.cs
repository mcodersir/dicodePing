using Xunit;

namespace ServiceLib.Tests;

public class EntryHopRuntimePersistenceTests
{
    [Fact]
    public async Task ScanCompletionSavesLiveSettingsAndOnlyMergesRuntimeMetadata()
    {
        var live = new Config
        {
            IndexId = "initial-profile",
            UiItem = new UIItem { CurrentTheme = "Dark" },
            EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, Policy = "first" },
        };
        var snapshot = JsonUtils.DeepCopy(live)!;
        var request = EntryHopLaunchOptions.Capture(snapshot.EntryHopItem);

        // These edits arrived after BuildAll captured its deep connection snapshot.
        live.IndexId = "newly-selected-profile";
        live.UiItem.CurrentTheme = "Light";
        snapshot.EntryHopItem.Port = 61234;
        snapshot.EntryHopItem.LastTransport = "masque-h2";
        snapshot.EntryHopItem.NetworkKey = "fixture-network";
        snapshot.EntryHopItem.ConsecutiveFailures = 2;

        Config? saved = null;
        Assert.True(await EntryHopLaunchOptions.PersistRuntimeOutcomeAsync(snapshot, request, live,
            candidate => { saved = candidate; return Task.FromResult(0); }));
        Assert.Same(live, saved);
        Assert.Equal("newly-selected-profile", saved!.IndexId);
        Assert.Equal("Light", saved.UiItem.CurrentTheme);
        Assert.Equal("initial-profile", snapshot.IndexId);
        Assert.Equal("masque-h2", live.EntryHopItem.LastTransport);
        Assert.Equal("fixture-network", live.EntryHopItem.NetworkKey);
        Assert.Equal(61234, live.EntryHopItem.Port);
        Assert.Equal(2, live.EntryHopItem.ConsecutiveFailures);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("policy")]
    [InlineData("sni")]
    [InlineData("port")]
    public async Task ObsoleteScanCannotOverwriteAChangedEntryHopIntent(string change)
    {
        var live = new Config { EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, LastTransport = "old" } };
        var snapshot = JsonUtils.DeepCopy(live)!;
        var request = EntryHopLaunchOptions.Capture(snapshot.EntryHopItem);
        snapshot.EntryHopItem.Port = 61081;
        snapshot.EntryHopItem.LastTransport = "new";
        switch (change)
        {
            case "disable": live.EntryHopItem.Enabled = false; break;
            case "policy": live.EntryHopItem.Policy = "best"; break;
            case "sni": live.EntryHopItem.MasqueSni = "new.example.test"; break;
            case "port": live.EntryHopItem.Port = 61090; break;
        }
        var saved = false;
        Assert.False(await EntryHopLaunchOptions.PersistRuntimeOutcomeAsync(snapshot, request, live,
            candidate => { saved = true; return Task.FromResult(0); }));
        Assert.False(saved);
        Assert.Equal("old", live.EntryHopItem.LastTransport);
        Assert.Equal(change == "port" ? 61090 : 61080, live.EntryHopItem.Port);
    }

    [Fact]
    public void SameHelperIdentityIgnoresHealthMetadataButDetectsTransportPolicyAndNetworkChanges()
    {
        var item = new EntryHopItem { Enabled = true };
        var baseline = EntryHopLaunchOptions.ConnectionKey(item, "network-a", null);
        item.LastTransport = "wireguard";
        item.NetworkKey = "new";
        item.ConsecutiveFailures = 4;
        Assert.Equal(baseline, EntryHopLaunchOptions.ConnectionKey(item, "network-a", null));
        Assert.NotEqual(baseline, EntryHopLaunchOptions.ConnectionKey(item, "network-b", null));
        Assert.NotEqual(baseline, EntryHopLaunchOptions.ConnectionKey(item, "network-a", "socks5://127.0.0.1:61080"));
        item.Policy = "best";
        Assert.NotEqual(baseline, EntryHopLaunchOptions.ConnectionKey(item, "network-a", null));
    }
}
