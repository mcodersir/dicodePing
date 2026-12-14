using System.Runtime.InteropServices;
using ServiceLib.Services;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class Release5191Tests
{
    [Theory]
    [InlineData(ECoreType.sing_box, "sing-box version 1.15.0-alpha.18\nEnvironment: go1.25.0", "1.15.0-alpha.18")]
    [InlineData(ECoreType.aether, "aether v2.5.0", "2.5.0")]
    [InlineData(ECoreType.aether, "2.5", "2.5")]
    [InlineData(ECoreType.usque, "usque version 5.0.0", "5.0.0")]
    [InlineData(ECoreType.Xray, "Xray 26.12.14 (Xray, Penetrates Everything.)", "26.12.14")]
    public void CoreRuntimeVersionParsesPrereleaseAndFallbackOutputs(ECoreType core, string output, string expected)
    {
        Assert.Equal(new SemanticVersion(expected), CoreRuntimeVersion.Parse(core, output));
    }

    [Fact]
    public void CoreStoreParseSha256HandlesChecksumsAndXrayDgst()
    {
        var expected = "a1b2c3d4e5f60718293a4b5c6d7e8f901234567890abcdef1234567890abcdef";
        var checksums = $"0000000000000000000000000000000000000000000000000000000000000000  other.zip\n{expected}  sing-box-1.15.0-alpha.18-windows-amd64.zip";
        Assert.Equal(expected, CoreStoreUpdateService.ParseSha256ForAsset(checksums, "sing-box-1.15.0-alpha.18-windows-amd64.zip"));

        var dgst = $"MD5= 1234\nSHA2-256= {expected.ToUpperInvariant()}";
        Assert.Equal(expected, CoreStoreUpdateService.ParseSha256ForAsset(dgst, "Xray-windows-64.zip"));
    }

    [Fact]
    public void CoreStoreMatchReleaseAssetFindsCurrentPlatformAssetAndSkipsChecksums()
    {
        var osToken = Utils.IsWindows() ? "windows" : Utils.IsLinux() ? "linux" : "darwin";
        var archToken = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "386",
            _ => "amd64",
        };
        var ext = Utils.IsWindows() ? ".zip" : ".tar.gz";
        var targetName = $"sing-box-1.15.0-alpha.18-{osToken}-{archToken}{ext}";
        var assets = new List<CoreStoreUpdateService.GitHubAssetMetadata>
        {
            new($"{targetName}.sha256", "https://example.invalid/sha256", null, 64),
            new(targetName, "https://example.invalid/bin", null, 123456),
        };

        var matched = CoreStoreUpdateService.MatchReleaseAsset(ECoreType.sing_box, assets, "sing-box-1.15.0-windows-amd64.zip");
        Assert.NotNull(matched);
        Assert.Equal(targetName, matched!.Name);
    }

    [Fact]
    public void GpsSpoofingParsesGeoIpCoordinatesAndCountryFallbacks()
    {
        var direct = DesktopGpsSpoofingService.ParseGeoCoordinates("""{"country_code":"DE","city":"Frankfurt","latitude":50.1109,"longitude":8.6821}""");
        Assert.NotNull(direct);
        Assert.Equal(50.1109, direct!.Latitude, 4);
        Assert.Equal(8.6821, direct.Longitude, 4);
        Assert.Equal("Frankfurt, DE", direct.Label);

        var loc = DesktopGpsSpoofingService.ParseGeoCoordinates("""{"country":"NL","city":"Amsterdam","loc":"52.3676,4.9041"}""");
        Assert.NotNull(loc);
        Assert.Equal(52.3676, loc!.Latitude, 4);

        var fallback = DesktopGpsSpoofingService.ParseGeoCoordinates("""{"country_code":"GB","ip":"1.2.3.4"}""");
        Assert.NotNull(fallback);
        Assert.Equal("London, GB", fallback!.Label);

        var script = DesktopGpsSpoofingService.BuildGeolocationOverrideScript(52.52, 13.405, 25);
        Assert.Contains("navigator", script);
        Assert.Contains("52.52", script);
        Assert.Contains("13.405", script);
    }

    [Fact]
    public void EntryHopDefaultsUseChatGptSniAndAutoIpv6()
    {
        var item = new EntryHopItem();
        Assert.Equal("android.chat.openai.com,chatgpt.com,grok.com,openai.com", item.MasqueSni);
        Assert.Equal("auto", item.Ipv6Mode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SingboxGenerateClientConfigContentPopulatesManagedFilterStartup(bool isTunEnabled, bool useEntryHop)
    {
        var enabledConfig = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        enabledConfig.TunModeItem.EnableTun = isTunEnabled;
        enabledConfig.GuiItem.BlockManagedAdvertisingDomains = true;
        enabledConfig.GuiItem.BlockManagedTrackingDomains = true;
        enabledConfig.GuiItem.BlockManagedUdp443 = true;
        CoreConfigTestFactory.BindAppManagerConfig(enabledConfig);

        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box);
        var enabledContext = CoreConfigTestFactory.CreateContext(enabledConfig, node, ECoreType.sing_box) with
        {
            IsTunEnabled = isTunEnabled,
            UseEntryHop = useEntryHop,
        };
        var enabledResult = new CoreConfigSingboxService(enabledContext).GenerateClientConfigContent();

        Assert.True(enabledResult.Success, enabledResult.Msg);
        Assert.Equal(DesktopManagedFilterConfiguration.RuleIncluded, enabledResult.ManagedFilterStartup.Advertising);
        Assert.Equal(DesktopManagedFilterConfiguration.RuleIncluded, enabledResult.ManagedFilterStartup.Tracking);
        Assert.Equal(DesktopManagedFilterConfiguration.RuleIncluded, enabledResult.ManagedFilterStartup.Udp443);

        var disabledConfig = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        disabledConfig.TunModeItem.EnableTun = isTunEnabled;
        disabledConfig.GuiItem.BlockManagedAdvertisingDomains = false;
        disabledConfig.GuiItem.BlockManagedTrackingDomains = false;
        disabledConfig.GuiItem.BlockManagedUdp443 = false;
        CoreConfigTestFactory.BindAppManagerConfig(disabledConfig);

        var disabledContext = CoreConfigTestFactory.CreateContext(disabledConfig, node, ECoreType.sing_box) with
        {
            IsTunEnabled = isTunEnabled,
            UseEntryHop = useEntryHop,
        };
        var disabledResult = new CoreConfigSingboxService(disabledContext).GenerateClientConfigContent();

        Assert.True(disabledResult.Success, disabledResult.Msg);
        Assert.Equal(DesktopManagedFilterConfiguration.NotRequested, disabledResult.ManagedFilterStartup.Advertising);
        Assert.Equal(DesktopManagedFilterConfiguration.NotRequested, disabledResult.ManagedFilterStartup.Tracking);
        if (isTunEnabled)
        {
            Assert.Equal(DesktopManagedFilterConfiguration.RuleIncluded, disabledResult.ManagedFilterStartup.Udp443);
        }
        else
        {
            Assert.Equal(DesktopManagedFilterConfiguration.NotRequested, disabledResult.ManagedFilterStartup.Udp443);
        }
    }

    [Fact]
    public async Task CoreConfigClashServiceInjectsManagedModuleRulesWhenEnabled()
    {
        var tempDir = Directory.CreateTempSubdirectory("dicode-5191-clash-");
        try
        {
            var inputPath = Path.Combine(tempDir.FullName, "input.yaml");
            var outputPath = Path.Combine(tempDir.FullName, "output.yaml");
            await File.WriteAllTextAsync(inputPath, "proxies: []\nrules:\n  - MATCH,proxy\n", TestContext.Current.CancellationToken);

            var config = CoreConfigTestFactory.CreateConfig(ECoreType.mihomo);
            config.GuiItem.BlockManagedAdvertisingDomains = true;
            config.GuiItem.BlockManagedTrackingDomains = true;
            config.GuiItem.BlockManagedUdp443 = true;
            config.GuiItem.BlockThreatDomains = true;
            config.GuiItem.AllowLocalNetworkAccess = true;
            config.GuiItem.EnableIranSmartRouting = true;
            config.GuiItem.ProtectIpv6Leak = true;
            CoreConfigTestFactory.BindAppManagerConfig(config);

            var node = new ProfileItem
            {
                IndexId = "clash-5191-1",
                ConfigType = EConfigType.Custom,
                CoreType = ECoreType.mihomo,
                Remarks = "clash-5191",
                Address = inputPath,
            };

            var result = await new CoreConfigClashService(config, isTunEnabled: false).GenerateClientCustomConfig(node, outputPath);
            Assert.True(result.Success, result.Msg);

            var yamlText = await File.ReadAllTextAsync(outputPath, TestContext.Current.CancellationToken);
            var parsed = YamlUtils.FromYaml<Dictionary<string, object>>(yamlText);
            Assert.NotNull(parsed);
            Assert.True(parsed!.TryGetValue("rules", out var rawRules));
            var rules = Assert.IsType<List<object>>(rawRules).Select(item => item?.ToString() ?? string.Empty).ToList();

            Assert.Contains("DOMAIN-SUFFIX,doubleclick.net,REJECT", rules);
            Assert.Contains("DOMAIN-SUFFIX,google-analytics.com,REJECT", rules);
            Assert.Contains("DOMAIN-SUFFIX,coinhive.com,REJECT", rules);
            Assert.Contains("AND,((NETWORK,UDP),(DST-PORT,443)),REJECT", rules);
            Assert.Contains($"DOMAIN-SUFFIX,ir,{Global.DirectTag}", rules);
            Assert.Contains($"IP-CIDR,192.168.0.0/16,{Global.DirectTag},no-resolve", rules);
            Assert.Contains("IP-CIDR6,::/0,REJECT,no-resolve", rules);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
