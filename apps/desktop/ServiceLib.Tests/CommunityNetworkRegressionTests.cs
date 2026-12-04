using ServiceLib.Handler.Fmt;
using ServiceLib.Services.CoreConfig;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests;

public class CommunityNetworkRegressionTests
{
    [Theory]
    [InlineData("xhttp", "", "", ECoreType.Xray)]
    [InlineData("ws", "{}", "", ECoreType.Xray)]
    [InlineData("ws", "", "oob.0", ECoreType.Xray)]
    [InlineData("ws", "", "", ECoreType.sing_box)]
    public void ImportedCommunityRoutesUseACompatibleDefaultCore(
        string transport, string mask, string dialMode, ECoreType expected)
    {
        var profile = Assert.IsType<ProfileItem>(VLESSFmt.Resolve(
            $"vless://cd531af0-7616-4b2a-973d-c3f637ec2350@192.0.2.10:443?security=tls&type={transport}&sni=fixture.example&host=fixture.example&path=%2Ffixture&fm={Uri.EscapeDataString(mask)}&dialMode={dialMode}",
            out _));
        Assert.Null(profile.CoreType);
        Assert.Equal(expected, AppManager.ResolveProfileCore(profile, ECoreType.sing_box));

        profile.CoreType = ECoreType.sing_box;
        Assert.Equal(ECoreType.sing_box, AppManager.ResolveProfileCore(profile, ECoreType.Xray));
    }

    [Theory]
    [InlineData("tls", "edge.example", "front.example:443", "", "edge.example")]
    [InlineData("tls", "edge.example", "front.example", "", "front.example")]
    [InlineData("tls", "edge.example", "front.example:443", "explicit.example", "explicit.example")]
    [InlineData("reality", "edge.example", "front.example", "", "front.example")]
    [InlineData("reality", "edge.example", "front.example:443", "", "edge.example")]
    [InlineData("reality", "edge.example", "front.example:443", "explicit.example", "explicit.example")]
    [InlineData("tls", "192.0.2.10", "front.example:443", "", "front.example")]
    [InlineData("tls", "192.0.2.10", "front.example:65536", "", null)]
    [InlineData("tls", "192.0.2.10", "192.0.2.11:443", "", null)]
    [InlineData("tls", "edge.example", "", "", "edge.example")]
    public void CommunityImportedTransportKeepsHttpAuthoritySeparateFromTlsName(
        string security, string address, string authority, string explicitSni, string? expectedSni)
    {
        const string id = "cd531af0-7616-4b2a-973d-c3f637ec2350";
        var profile = VLESSFmt.Resolve(
            $"vless://{id}@{address}:443?encryption=none&type=ws&security={security}&host={Uri.EscapeDataString(authority)}&path=%2Ffixture&sni={explicitSni}&pbk=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA#Community%20fixture",
            out var importMessage);
        Assert.True(profile is not null, importMessage);
        profile!.IndexId = id;
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, profile, ECoreType.Xray);

        foreach (var engine in new[] { "active", "single", "batch" })
        {
            var service = new CoreConfigV2rayService(context);
            var result = engine switch
            {
                "active" => service.GenerateClientConfigContent(),
                "single" => service.GenerateClientSpeedtestConfig(21512),
                _ => service.GenerateClientSpeedtestConfig([new ServerTestItem
                {
                    Profile = profile, IndexId = profile.IndexId, ConfigType = EConfigType.VLESS,
                    CoreType = ECoreType.Xray, Address = address, Port = 443,
                }])
            };
            Assert.True(result.Success, result.Msg);
            var json = JsonUtils.ParseJson(result.Data!.ToString()!)!;
            var outbound = json["outbounds"]!.AsArray().Single(o => o!["protocol"]!.GetValue<string>() == "vless")!;
            var stream = outbound["streamSettings"]!;
            var tls = stream[security == "tls" ? "tlsSettings" : "realitySettings"]!;
            Assert.Equal(authority, stream["wsSettings"]!["host"]?.GetValue<string>() ?? "");
            Assert.Equal("/fixture", stream["wsSettings"]!["path"]!.GetValue<string>());
            Assert.Equal(expectedSni, tls["serverName"]?.GetValue<string>());
            Assert.True(tls["allowInsecure"]?.GetValue<bool>() != true);
        }
    }
}
