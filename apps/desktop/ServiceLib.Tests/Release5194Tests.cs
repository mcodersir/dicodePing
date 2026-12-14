using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class Release5194Tests
{
    [Fact]
    public void VersionPinsMatch5194()
    {
        Assert.Equal("5.1.94", CoreInfoManager.Instance.GetCoreInfo(ECoreType.v2rayN)!.PinnedVersion);
        Assert.True(new GUIItem().AutoWarpFallbackEnabled);
    }

    [Fact]
    public void EmptyOnlyDomainFilterDoesNotForceDirectRouteOrBypassProxy()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        config.RoutingBasicItem.DomainFilterMode = "only";
        config.RoutingBasicItem.DomainFilterList = ["   ", ""];
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.sing_box);

        var result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var root = JsonNode.Parse(result.Data!.ToString()!)!;
        Assert.Equal(Global.ProxyTag, root["route"]!["final"]!.ToString());
    }

    [Theory]
    [InlineData("tunnel creation failed", true)]
    [InlineData("failed to configure tun interface", true)]
    [InlineData("wintun adapter already exists", true)]
    [InlineData("listen tcp 127.0.0.1:10808: bind failed", false)]
    public void WindowsTunRuntimeDetectsTunnelCreationFailures(string message, bool expected)
    {
        Assert.Equal(expected, WindowsTunRuntime.IsTunnelCreationFailure(message));
    }

    [Fact]
    public void FirefoxGeolocationOverrideScriptRoundTripsWithoutCorruptingUserPrefs()
    {
        var existing = "user_pref(\"browser.startup.page\", 3);\n";
        var block = WindowsSystemLocationService.BuildFirefoxUserJsBlock(52.52, 13.405, 25);
        Assert.Contains("geo.provider.testing\", true", block);
        Assert.Contains("52.52", block);
        Assert.Contains("13.405", block);

        var combined = existing + "\n" + block;
        var stripped = WindowsSystemLocationService.StripManagedBlock(combined);
        Assert.Contains("browser.startup.page", stripped);
        Assert.DoesNotContain("geo.provider.network.url", stripped);
    }

    [Fact]
    public async Task ConfigHandlerGetDefaultServerSupportsStandaloneEntryHopEvenWhenOtherServersExist()
    {
        SQLiteHelper.Instance.CreateTable<ProfileItem>();
        var cfg = new Config
        {
            IndexId = EntryHopConfiguration.StandaloneNodeId,
            EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, ChainRole = "standalone" },
        };
        var profile = await ConfigHandler.GetDefaultServer(cfg);
        Assert.NotNull(profile);
        Assert.True(EntryHopConfiguration.IsStandaloneNode(profile));
    }
}
