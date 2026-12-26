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
}
