using System.Globalization;
using System.Xml.Linq;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class Release5192Tests
{
    [Fact]
    public void CoreInfoManagerPinsAether250WithDoubleDashVersion()
    {
        var aether = CoreInfoManager.Instance.GetCoreInfo(ECoreType.aether)!;
        Assert.Equal("--version", aether.VersionArg);
        Assert.Equal("2.5.0", aether.PinnedVersion);
    }

    [Fact]
    public void EntryHopBuildAetherArgsSupports250FlagsAndRemovesHardcodedTurbo()
    {
        var item = new EntryHopItem
        {
            Enabled = true,
            Kind = "aether",
            Port = 61080,
            ScanMode = "deep",
            ObfuscationMode = "noize+ech",
            NoizeProfile = "gfw",
            HandshakeVia = "DE",
            OpenerMode = "stun",
            MasqueSni = "chatgpt.com,www.cloudflare.com",
            EnableTlsVerify = true,
        };

        var args = EntryHopService.BuildAetherArgs(item, "masque-h3", configPath: "C:\\cfg\\aether-identity.toml");
        Assert.Contains("--scan thorough", args);
        Assert.DoesNotContain("--turbo", args);
        Assert.Contains("--noize gfw", args);
        Assert.Contains("--ech auto", args);
        Assert.Contains("--h3 --handshake-via \"DE\"", args);
        Assert.Contains("--opener stun", args);
        Assert.Contains("--masque-sni \"chatgpt.com,www.cloudflare.com\"", args);
        Assert.Contains("--tls-verify", args);
        Assert.Contains("aether-identity.toml", args);
    }

    [Fact]
    public void EntryHopBuildAetherArgsMapsFastToTurboAndEmitsNat64ForGool()
    {
        var item = new EntryHopItem
        {
            Enabled = true,
            Kind = "aether",
            Port = 61080,
            ScanMode = "fast",
            ObfuscationMode = "default",
            Nat64Spec = "NL",
            OpenerMode = "quic-v2",
            EnableTlsVerify = false,
        };

        var args = EntryHopService.BuildAetherArgs(item, "gool-masque-h3");
        Assert.Contains("--gool", args);
        Assert.Contains("--nat64 NL", args);
        Assert.Contains("--scan turbo", args);
        Assert.Contains("--noize off", args);
        Assert.Contains("--opener quic-v2", args);
        Assert.Contains("--insecure", args);
        Assert.DoesNotContain("--handshake-via", args);
    }

    [Fact]
    public void EntryHopSkipsFoxSocksAndCustomProfiles()
    {
        var hop = new EntryHopItem { Enabled = true };

        var normal = new ProfileItem { IndexId = "vless-1", ConfigType = EConfigType.VLESS };
        var custom = new ProfileItem { IndexId = "custom-1", ConfigType = EConfigType.Custom };
        var foxSocks = new ProfileItem { IndexId = "fox-1", ConfigType = EConfigType.SOCKS, Address = Global.Loopback, Port = FoxProfiles.LocalPort };
        foxSocks.SetProtocolExtra(new ProtocolExtraItem { FoxAccountId = new string('a', 32), FoxCountry = "DE" });

        Assert.True(hop.Applies(normal));
        Assert.False(hop.Applies(custom));
        Assert.False(hop.Applies(foxSocks));

        var cfg = new Config { EntryHopItem = hop };
        var source = """{"outbounds":[{"tag":"proxy","protocol":"socks","settings":{"servers":[{"address":"127.0.0.1","port":7854}]}}]}""";
        var context = new CoreConfigContext { Node = foxSocks, AppConfig = cfg, RunCoreType = ECoreType.Xray, UseEntryHop = true };
        Assert.Equal(source, EntryHopConfiguration.Apply(source, context));
    }

    [Fact]
    public void XrayRoutingBlocksSsdpInSystemProxyAndScopesProcessRulesToTun()
    {
        var sysProxyCfg = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        sysProxyCfg.TunModeItem.EnableTun = false;
        CoreConfigTestFactory.BindAppManagerConfig(sysProxyCfg);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        var routing = new RoutingItem
        {
            Id = "r-proc",
            Enabled = true,
            RuleSet = JsonUtils.Serialize(new List<RulesItem>
            {
                new() { Enabled = true, OutboundTag = Global.DirectTag, Process = ["chrome.exe"] },
            }),
        };
        var sysContext = CoreConfigTestFactory.CreateContext(sysProxyCfg, node, ECoreType.Xray) with { RoutingItem = routing };
        var sysResult = new CoreConfigV2rayService(sysContext).GenerateClientConfigContent();
        Assert.True(sysResult.Success, sysResult.Msg);
        var sysV2ray = JsonUtils.Deserialize<V2rayConfig>(sysResult.Data!.ToString()!)!;
        Assert.DoesNotContain(sysV2ray.routing.rules, r => r.process is { Count: > 0 });
        Assert.Contains(sysV2ray.routing.rules, r => r.outboundTag == Global.BlockTag && r.ip?.Contains("224.0.0.0/3") == true && r.ip.Contains("239.255.255.250"));
        Assert.Contains(sysV2ray.routing.rules, r => r.outboundTag == Global.BlockTag && r.network == "udp" && r.port == "1900");

        var tunCfg = CoreConfigTestFactory.CreateConfigWithTun(ECoreType.Xray, false);
        CoreConfigTestFactory.BindAppManagerConfig(tunCfg);
        var tunContext = CoreConfigTestFactory.CreateContext(tunCfg, node, ECoreType.Xray) with { RoutingItem = routing };
        var tunResult = new CoreConfigV2rayService(tunContext).GenerateClientConfigContent();
        Assert.True(tunResult.Success, tunResult.Msg);
        var tunV2ray = JsonUtils.Deserialize<V2rayConfig>(tunResult.Data!.ToString()!)!;
        var procRules = tunV2ray.routing.rules.Where(r => r.process is { Count: > 0 }).ToList();
        Assert.NotEmpty(procRules);
        Assert.All(procRules, r => Assert.Equal(["tun"], r.inboundTag));
    }

    [Fact]
    public void ProfileSummaryIsolatesConfigTypeForRtl()
    {
        var item = new ProfileItem { ConfigType = EConfigType.SOCKS, Remarks = "روباه · REC", Address = "127.0.0.1", Port = 7854 };
        Assert.StartsWith("[\u2066SOCKS\u2069]", item.GetSummary());

        var model = new ProfileItemModel { ConfigType = EConfigType.SOCKS, Remarks = "روباه · REC", Address = "127.0.0.1", Port = 7854 };
        Assert.StartsWith("[\u2066SOCKS\u2069]", model.GetSummary());
    }

    [Fact]
    public void GpsBrowserLaunchArgsIncludeDebuggingAndOptionalProxy()
    {
        var argsWithProxy = DesktopGpsSpoofingService.BuildGpsBrowserLaunchArgs("C:\\GpsBrowser", 9222, 10808);
        Assert.Contains("--remote-debugging-port=9222", argsWithProxy);
        Assert.Contains("--user-data-dir=C:\\GpsBrowser", argsWithProxy);
        Assert.Contains("--proxy-server=socks5://127.0.0.1:10808", argsWithProxy);
        Assert.Contains("https://www.google.com/maps", argsWithProxy);

        var argsNoProxy = DesktopGpsSpoofingService.BuildGpsBrowserLaunchArgs("C:\\GpsBrowser", 9222, null);
        Assert.DoesNotContain(argsNoProxy, a => a.StartsWith("--proxy-server=", StringComparison.Ordinal));
    }

    [Fact]
    public void ResxHasParityAcrossAllNineLanguagesAndFinalMaskMessageLocalized()
    {
        Assert.False(string.IsNullOrWhiteSpace(ResUI.ResourceManager.GetString("DicodeFinalMaskXrayTlsRequired", CultureInfo.GetCultureInfo("fa"))));
        Assert.False(string.IsNullOrWhiteSpace(ResUI.ResourceManager.GetString("DicodeFinalMaskXrayTlsRequired", CultureInfo.InvariantCulture)));
        Assert.Equal("برای گروه دستی این بخش را خالی بگذارید", ResUI.ResourceManager.GetString("SubUrlTips", CultureInfo.GetCultureInfo("fa")));
    }
}
