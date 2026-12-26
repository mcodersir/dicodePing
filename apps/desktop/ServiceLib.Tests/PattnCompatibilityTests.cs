using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class PattnCompatibilityTests
{
    [Theory]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch)]
    [InlineData(SslPolicyErrors.RemoteCertificateNotAvailable)]
    public void HttpCertificateValidationRejectsSystemTrustErrors(SslPolicyErrors errors)
    {
        using var key = RSA.Create(2048);
        var req = new CertificateRequest("CN=example.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        Assert.False(new CertPemManager().ValidateRemoteCertificate(this, cert, null, errors));
        Assert.False(new CertPemManager().ValidateRemoteCertificate(this, null, null, SslPolicyErrors.None));
    }

    [Fact]
    public void SystemHostsResolvesEveryAliasButNotCommentsOrInvalidIp()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "127.0.0.1 alpha.test beta.test # comment\n::1 ipv6.test secondary.test\nbad invalid.test\n");
            var result = Utils.GetSystemHosts(path);
            Assert.Equal(4, result.Count);
            Assert.Equal("127.0.0.1", result["alpha.test"]);
            Assert.Equal("127.0.0.1", result["beta.test"]);
            Assert.Equal("::1", result["secondary.test"]);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("../out.json")]
    [InlineData(@"..\out.json")]
    [InlineData(@"C:\out.json")]
    [InlineData("guiNDB.db")]
    [InlineData("trailing.json.")]
    public void UnsafeConfigDeletionIsRejectedBeforeTouchingStorage(string name)
    {
        Assert.False(FileUtils.DeleteConfigFile(name));
    }

    [Fact]
    public async Task RoutingMoveUsesFinalIndexAndDoesNotMutateOnInvalidTarget()
    {
        var rules = new List<RulesItem> { new() { Remarks = "one" }, new() { Remarks = "two" }, new() { Remarks = "three" } };
        Assert.Equal(0, await ConfigHandler.MoveRoutingRule(rules, 0, EMove.Position, 2));
        Assert.Equal(new[] { "two", "three", "one" }, rules.Select(r => r.Remarks));
        Assert.Equal(-1, await ConfigHandler.MoveRoutingRule(rules, 0, EMove.Position, 9));
        Assert.Equal(new[] { "two", "three", "one" }, rules.Select(r => r.Remarks));
    }

    [Fact]
    public void EmptyDnsListsUseValidDefaultServers()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.sing_box);
        config.SimpleDNSItem.DirectDNS = " ";
        config.SimpleDNSItem.RemoteDNS = "";
        config.SimpleDNSItem.BootstrapDNS = "";
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(ECoreType.sing_box), ECoreType.sing_box);
        var result = new CoreConfigSingboxService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var servers = JsonNode.Parse(result.Data!.ToString()!)!["dns"]!["servers"]!.AsArray();
        Assert.Contains(servers, n => n?["tag"]?.ToString() == Global.SingboxLocalDNSTag);
        Assert.Contains(servers, n => n?["tag"]?.ToString() == Global.SingboxDirectDNSTag);
        Assert.Contains(servers, n => n?["tag"]?.ToString() == Global.SingboxRemoteDNSTag);
    }

    [Fact]
    public void GeneratedXrayUsesNativeMuxAndUnconditionalBlockFirewall()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        node.MuxEnabled = true;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var outbounds = JsonNode.Parse(result.Data!.ToString()!)!["outbounds"]!.AsArray();
        var proxy = outbounds.Single(n => n?["tag"]?.ToString() == Global.ProxyTag)!;
        Assert.Null(proxy["mux"]);
        Assert.Equal(8, proxy["settings"]!["multiplex"]!["maxInnerConns"]!.GetValue<int>());
        Assert.Equal(16, proxy["settings"]!["multiplex"]!["xudpMaxInnerConns"]!.GetValue<int>());
        var block = outbounds.Single(n => n?["tag"]?.ToString() == Global.BlockTag)!;
        Assert.Equal("freedom", block["protocol"]!.ToString());
        var rule = block["settings"]!["firewall"]![0]!.AsObject();
        Assert.Equal("block", rule["action"]!.ToString());
        Assert.Single(rule);
        Assert.Null(block["streamSettings"]?["sockopt"]?["dialerProxy"]);
    }

    [Fact]
    public async Task VerifiedNativeXrayAcceptsBlockAndMultiplexWithoutLegacyWarning()
    {
        var binary = Environment.GetEnvironmentVariable("DICODE_XDRIVE_TEST_XRAY");
        if (string.IsNullOrEmpty(binary)) Assert.Skip("Set DICODE_XDRIVE_TEST_XRAY to the verified Xray binary.");
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        node.MuxEnabled = true;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var fixture = JsonNode.Parse(result.Data!.ToString()!)!;
        // Remove unrelated runtime addresses/log files, leaving the generated outbound definitions.
        var outbounds = new JsonArray(fixture["outbounds"]!.AsArray()
            .Where(n => n?["tag"]?.ToString() is "proxy" or "block").Select(n => n?.DeepClone()).ToArray());
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, new JsonObject { ["inbounds"] = new JsonArray(), ["outbounds"] = outbounds }.ToJsonString(),
                TestContext.Current.CancellationToken);
            var psi = new ProcessStartInfo(binary!) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            psi.ArgumentList.Add("run"); psi.ArgumentList.Add("-test"); psi.ArgumentList.Add("-c"); psi.ArgumentList.Add(path);
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(timeout.Token);
            var output = await stdout + await stderr;
            Assert.True(process.ExitCode == 0, output);
            Assert.DoesNotContain("\"mux\"", output, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"blackhole\" outbound", output, StringComparison.OrdinalIgnoreCase);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void XrayTunSettingsKeepDefaultsAndLocalProxyIndependent()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.TunModeItem.EnableTun = true;
        config.TunModeItem.EnableIPv6Address = true;
        config.Inbound[0].RouteOnly = false;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray), ECoreType.Xray)
            with { IsLinux = true };
        JsonNode Generate()
        {
            var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
            Assert.True(result.Success, result.Msg);
            return JsonNode.Parse(result.Data!.ToString()!)!["inbounds"]!;
        }

        var defaults = Generate().AsArray();
        var tun = defaults.Single(n => n?["protocol"]?.ToString() == "tun")!;
        Assert.True(tun["settings"]!["autoSystemDnsToGateway"]!.GetValue<bool>());
        Assert.False(tun["sniffing"]!["routeOnly"]!.GetValue<bool>());
        Assert.Contains(tun["settings"]!["gateway"]!.AsArray(), n => n?.ToString() == Global.TunIPv6Address.First());
        Assert.StartsWith("3fff:", Global.TunIPv6Address.First());
        Assert.Contains("fc00::172:18:0:1/126", Global.TunIPv6Address);

        config.TunModeItem.AutoSystemDnsToGateway = false;
        config.TunModeItem.XrayRouteOnly = true;
        config.TunModeItem.IPv6Address = "fc00::172:18:0:1/126";
        var changed = Generate().AsArray();
        tun = changed.Single(n => n?["protocol"]?.ToString() == "tun")!;
        Assert.False(tun["settings"]!["autoSystemDnsToGateway"]!.GetValue<bool>());
        Assert.True(tun["sniffing"]!["routeOnly"]!.GetValue<bool>());
        Assert.Contains(tun["settings"]!["gateway"]!.AsArray(), n => n?.ToString() == config.TunModeItem.IPv6Address);
        var proxy = changed.First(n => n?["protocol"]?.ToString() != "tun")!;
        Assert.False(proxy["sniffing"]!["routeOnly"]!.GetValue<bool>());

        config.RoutingBasicItem.DomainFilterMode = "only";
        config.RoutingBasicItem.DomainFilterList = ["example.test"];
        config.TunModeItem.XrayRouteOnly = false;
        var filtered = Generate().AsArray();
        Assert.True(filtered.Single(n => n?["protocol"]?.ToString() == "tun")!["sniffing"]!["routeOnly"]!.GetValue<bool>());
    }

    [Fact]
    public void AetherLegacyPermissionRepairRecognizesOnlyExactOldAclShape()
    {
        if (!OperatingSystem.IsWindows()) return;
        var admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
        var user = new System.Security.Principal.SecurityIdentifier("S-1-5-21-99-99-99-1001");
        var unknown = new System.Security.Principal.SecurityIdentifier("S-1-5-21-99-99-99-1002");
        var security = new System.Security.AccessControl.FileSecurity();
        security.SetOwner(admins);
        security.SetAccessRuleProtection(true, false);
        void Allow(System.Security.Principal.SecurityIdentifier id) =>
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(id,
                System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
        Allow(admins); Allow(system);
        Assert.True(AetherLegacyIdentityAccess.CanRepair(security, user));
        Allow(unknown);
        Assert.False(AetherLegacyIdentityAccess.CanRepair(security, user));
    }
}
