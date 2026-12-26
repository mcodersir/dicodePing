using ServiceLib.Handler.SysProxy;
using ServiceLib.Services;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class Release5193Tests
{
    [Fact]
    public void CoreInfoManagerPins5193Versions()
    {
        Assert.Equal("5.1.95", CoreInfoManager.Instance.GetCoreInfo(ECoreType.v2rayN)!.PinnedVersion);
        Assert.Equal("26.12.25", CoreInfoManager.Instance.GetCoreInfo(ECoreType.Xray)!.PinnedVersion);
        Assert.Equal("1.19.36", CoreInfoManager.Instance.GetCoreInfo(ECoreType.mihomo)!.PinnedVersion);
        Assert.Equal("5.0.0", CoreInfoManager.Instance.GetCoreInfo(ECoreType.usque)!.PinnedVersion);
        Assert.Equal("2.5.4", CoreInfoManager.Instance.GetCoreInfo(ECoreType.aether)!.PinnedVersion);
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void StandaloneEntryHopBuildsTerminalSocksOutboundWithoutThrowing(ECoreType core)
    {
        var config = new Config
        {
            EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, ChainRole = "standalone" },
        };
        var context = new CoreConfigContext
        {
            Node = EntryHopItem.CreateStandaloneProfile(config.EntryHopItem),
            AppConfig = config,
            RunCoreType = core,
            UseEntryHop = true,
        };

        var root = JsonNode.Parse(EntryHopConfiguration.Apply("""{"outbounds":[]}""", context))!;
        var outbounds = root["outbounds"]!.AsArray();
        var proxy = Assert.Single(outbounds);
        Assert.Equal(Global.ProxyTag, proxy!["tag"]!.ToString());
        if (core == ECoreType.sing_box)
        {
            Assert.Equal("socks", proxy["type"]!.ToString());
            Assert.Equal("127.0.0.1", proxy["server"]!.ToString());
            Assert.Equal(61080, proxy["server_port"]!.GetValue<int>());
        }
        else
        {
            Assert.Equal("socks", proxy["protocol"]!.ToString());
            Assert.Equal("127.0.0.1", proxy["settings"]!["servers"]![0]!["address"]!.ToString());
            Assert.Equal(61080, proxy["settings"]!["servers"]![0]!["port"]!.GetValue<int>());
        }
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public async Task CoreConfigContextBuilderSynthesizesStandaloneWarpWhenNoServerSelected(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, ChainRole = "standalone" };
        CoreConfigTestFactory.BindAppManagerConfig(config);
        ServiceLib.Helper.SQLiteHelper.Instance.CreateTable<ProfileItem>();
        ServiceLib.Helper.SQLiteHelper.Instance.CreateTable<RoutingItem>();
        ServiceLib.Helper.SQLiteHelper.Instance.CreateTable<DNSItem>();
        ServiceLib.Helper.SQLiteHelper.Instance.CreateTable<FullConfigTemplateItem>();

        var built = await CoreConfigContextBuilder.Build(config, new ProfileItem());
        Assert.True(built.Success);
        Assert.True(built.Context.UseEntryHop);
        Assert.True(EntryHopConfiguration.IsStandaloneNode(built.Context.Node));
        Assert.Equal(61080, built.Context.Node.Port);
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ExitChainRoleRoutesUserTrafficToWarpAndUpstreamInboundToProtonOrProxy(ECoreType core)
    {
        var config = new Config
        {
            EntryHopItem = new EntryHopItem { Enabled = true, Port = 61080, ChainRole = "exit" },
        };
        var foxSocks = new ProfileItem
        {
            IndexId = "fox-exit-1",
            ConfigType = EConfigType.SOCKS,
            Address = Global.Loopback,
            Port = FoxProfiles.LocalPort,
        };
        foxSocks.SetProtocolExtra(new ProtocolExtraItem { FoxAccountId = new string('b', 32), FoxCountry = "NL" });
        Assert.True(config.EntryHopItem.Applies(foxSocks));

        var context = new CoreConfigContext
        {
            Node = foxSocks,
            AppConfig = config,
            RunCoreType = core,
            UseEntryHop = true,
            ExitUpstreamPort = 61089,
        };
        var source = core == ECoreType.sing_box
            ? """{"inbounds":[{"type":"socks","tag":"socks","listen":"127.0.0.1","listen_port":10808}],"outbounds":[{"tag":"proxy","type":"socks","server":"127.0.0.1","server_port":7854}],"route":{"rules":[]}}"""
            : """{"inbounds":[{"protocol":"socks","tag":"socks","listen":"127.0.0.1","port":10808}],"outbounds":[{"tag":"proxy","protocol":"socks","settings":{"servers":[{"address":"127.0.0.1","port":7854}]}}],"routing":{"rules":[]}}""";

        var root = JsonNode.Parse(EntryHopConfiguration.Apply(source, context))!;
        var outbounds = root["outbounds"]!.AsArray();
        Assert.Contains(outbounds, o => o!["tag"]?.ToString() == Global.ProxyTag);
        Assert.Contains(outbounds, o => o!["tag"]?.ToString() == EntryHopConfiguration.ExitUpstreamOutboundTag);
        var inbounds = root["inbounds"]!.AsArray();
        Assert.Contains(inbounds, i => i!["tag"]?.ToString() == EntryHopConfiguration.ExitUpstreamInboundTag);
        var rules = (core == ECoreType.sing_box ? root["route"]!["rules"] : root["routing"]!["rules"])!.AsArray();
        var topRule = rules[0]!.AsObject();
        Assert.Equal(
            EntryHopConfiguration.ExitUpstreamOutboundTag,
            topRule[core == ECoreType.sing_box ? "outbound" : "outboundTag"]!.ToString());
    }

    [Fact]
    public void AetherUsesWritableConfigWorkdirRegisterFlagsExplicitH2AndEnvVars()
    {
        var aetherWorkDir = EntryHopService.GetAetherWorkDir();
        Assert.Equal(Utils.GetConfigPath("aether"), aetherWorkDir);
        Assert.DoesNotContain(Path.Combine("bin", "aether"), aetherWorkDir, StringComparison.OrdinalIgnoreCase);

        var item = new EntryHopItem
        {
            Enabled = true,
            Kind = "aether",
            Port = 61080,
            ObfuscationMode = "fragment",
            MasqueSni = "auto",
            HandshakeVia = "socks5://127.0.0.1:61089",
        };

        var regArgs = EntryHopService.BuildAetherRegisterArgs(item, "masque-h2", Path.Combine(aetherWorkDir, "aether-masque-identity.toml"));
        Assert.Contains("--register masque", regArgs);
        Assert.Contains("--config", regArgs);
        Assert.DoesNotContain("--masque-sni \"auto\"", regArgs);

        Assert.Equal("wg", EntryHopService.GetAetherRegisterProtocol("wireguard"));
        Assert.Equal("gool", EntryHopService.GetAetherRegisterProtocol("gool-masque-h2"));
        Assert.Equal("mim", EntryHopService.GetAetherRegisterProtocol("mim-h2"));

        var runArgs = EntryHopService.BuildAetherArgs(item, "masque-h2");
        Assert.Contains("--h2", runArgs);
        Assert.Contains("--upstream \"socks5://127.0.0.1:61089\"", runArgs);
        Assert.DoesNotContain("--masque-sni \"auto\"", runArgs);

        var env = EntryHopService.BuildAetherEnvironment(item, "masque-h2");
        Assert.Equal("1", env["AETHER_MASQUE_HTTP2"]);
        Assert.Equal("1280", env["AETHER_MASQUE_MTU"]);
        Assert.Equal("1", env["AETHER_MASQUE_H2_FRAGMENT_SNI"]);
    }

    [Fact]
    public void UsqueUsesWritableWorkdirAcceptsTosRecoversCorruptJsonAndExpandsAutoSni()
    {
        var usqueWorkDir = EntryHopService.GetUsqueWorkDir();
        Assert.Equal(Utils.GetConfigPath("usque"), usqueWorkDir);

        var regArgs = EntryHopService.BuildUsqueRegisterArgs(Path.Combine(usqueWorkDir, "usque-identity.json"));
        Assert.Contains("register --accept-tos", regArgs);

        var item = new EntryHopItem { Enabled = true, Kind = "usque", Port = 61080, MasqueSni = "auto" };
        var runArgs = EntryHopService.BuildUsqueRunArgs(item, "masque-h2", Path.Combine(usqueWorkDir, "usque-identity.json"));
        Assert.Contains("--http2", runArgs);
        Assert.DoesNotContain("--sni-address \"auto\"", runArgs);
        Assert.Contains("--sni-address \"android.chat.openai.com\"", runArgs);

        var tempDir = Directory.CreateTempSubdirectory("dicode-usque-json-");
        try
        {
            var emptyPath = Path.Combine(tempDir.FullName, "empty.json");
            File.WriteAllText(emptyPath, "");
            Assert.False(EntryHopService.IsValidUsqueIdentityFile(emptyPath));

            var corruptPath = Path.Combine(tempDir.FullName, "corrupt.json");
            File.WriteAllText(corruptPath, "{not-valid-json");
            Assert.False(EntryHopService.IsValidUsqueIdentityFile(corruptPath));

            var validPath = Path.Combine(tempDir.FullName, "valid.json");
            File.WriteAllText(validPath, """{"private_key":"abc","endpoint_pub_key":"pub","id":"123","access_token":"test","endpoint_v4":"192.0.2.1","ipv4":"192.0.2.2"}""");
            Assert.True(EntryHopService.IsValidUsqueIdentityFile(validPath));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    [Fact]
    public void CandidateSnisExpandCommaAndAutoForBothAetherAndUsqueAndPrioritizeH2WhenBlocked()
    {
        var aetherItem = new EntryHopItem
        {
            Kind = "aether",
            MasqueSni = "chatgpt.com, grok.com, auto",
            ObfuscationMode = "fragment",
        };
        var aetherSnis = EntryHopService.GetCandidateSnis(aetherItem, "masque-h2");
        Assert.Equal(["chatgpt.com", "grok.com", "android.chat.openai.com", "openai.com"], aetherSnis);
        Assert.Equal("masque-h2", EntryHopService.Candidates(aetherItem)[0]);

        var usqueItem = new EntryHopItem
        {
            Kind = "usque",
            MasqueSni = "android.chat.openai.com,chatgpt.com",
            ConsecutiveFailures = 1,
        };
        var usqueSnis = EntryHopService.GetCandidateSnis(usqueItem, "masque-h2");
        Assert.Equal(["android.chat.openai.com", "chatgpt.com"], usqueSnis);
        Assert.Equal("masque-h2", EntryHopService.Candidates(usqueItem)[0]);
    }

    [Theory]
    [InlineData("geosite", "../evil")]
    [InlineData("geoip", "a/b")]
    [InlineData("geosite", @"a\b")]
    [InlineData("geoip", "foo..bar")]
    [InlineData("..", "cn")]
    public void UpdateServiceRejectsSrsPathTraversal(string type, string srsName)
    {
        Assert.Null(UpdateService.ResolveSafeSrsTargetPath(type, srsName));
    }

    [Fact]
    public void UpdateServiceResolvesValidSrsInsideSrssDirectory()
    {
        var resolved = UpdateService.ResolveSafeSrsTargetPath("geosite", "cn");
        Assert.NotNull(resolved);
        var srssRoot = Path.GetFullPath(Utils.GetBinPath("srss"));
        Assert.StartsWith(srssRoot, resolved!);
        Assert.EndsWith("geosite-cn.srs", resolved!);
    }

    [Fact]
    public async Task SqliteHelperSupportsParameterizedExecuteAndQuerySafely()
    {
        var id = "param-test-" + Guid.NewGuid().ToString("N");
        var injectedRemarks = "evil' OR '1'='1";
        var profile = new ProfileItem
        {
            IndexId = id,
            ConfigType = EConfigType.VLESS,
            Remarks = injectedRemarks,
            Address = "example.com",
            Port = 443,
            Subid = "sub-'quoted",
        };
        await SQLiteHelper.Instance.InsertAsync(profile);
        try
        {
            var rows = await SQLiteHelper.Instance.QueryAsync<ProfileItem>(
                "SELECT * FROM ProfileItem WHERE IndexId = ? AND Remarks = ?",
                id,
                injectedRemarks);
            var matched = Assert.Single(rows);
            Assert.Equal(id, matched.IndexId);
            Assert.Equal(injectedRemarks, matched.Remarks);

            var deleted = await SQLiteHelper.Instance.ExecuteAsync(
                "DELETE FROM ProfileItem WHERE IndexId = ? AND Subid = ?",
                id,
                "sub-'quoted");
            Assert.Equal(1, deleted);
        }
        finally
        {
            await SQLiteHelper.Instance.ExecuteAsync("DELETE FROM ProfileItem WHERE IndexId = ?", id);
        }
    }

    [Fact]
    public void ProgramFilesDeploymentKeepsLocalAppDataEvenWhenElevatedUnlessOverrideSet()
    {
        var programFiles = OperatingSystem.IsWindows() ? @"C:\Program Files" : "/opt/program-files";
        var installedBase = Path.Combine(programFiles, "DicodePing");
        var localAppData = OperatingSystem.IsWindows() ? @"C:\Users\Admin\AppData\Local" : "/home/admin/.local/share";

        Assert.True(Utils.IsUnderProgramFiles(installedBase, programFiles));
        Assert.False(Utils.IsUnderProgramFiles(Path.Combine(localAppData, "Portable"), programFiles));

        var resolvedDefault = Utils.ResolveStartupPath(null, null, installedBase, localAppData, isProgramFilesDeployment: true);
        Assert.Equal(Path.Combine(localAppData, "DicodePing"), resolvedDefault);

        var explicitOverride = OperatingSystem.IsWindows() ? @"D:\CustomDicodeData" : "/tmp/custom-dicode-data";
        var resolvedOverride = Utils.ResolveStartupPath(explicitOverride, null, installedBase, localAppData, isProgramFilesDeployment: true);
        Assert.Equal(Path.GetFullPath(explicitOverride), resolvedOverride);
    }

    [Fact]
    public void ProxySettingWindowsFiltersInvalidAndDuplicateRasEntries()
    {
        if (!OperatingSystem.IsWindows()) return;
        var filtered = ProxySettingWindows.FilterRasEntryNames(
            [null, "", "   ", "MyVPN\0garbage", "myvpn", "Work Dialup  ", "\0"]);
        Assert.Equal(["MyVPN", "Work Dialup"], filtered);
    }
}
