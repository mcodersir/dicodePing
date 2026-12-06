using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

public class ManagedConnectionAdBlockTests
{
    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ManagedRoutes_AddOnlyScopedAdvertisingRule(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        const string host = "doubleclick.net";
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, core);
        JsonArray Rules()
        {
            var result = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            Assert.True(result.Success, result.Msg);
            var json = JsonNode.Parse(result.Data!.ToString()!)!;
            return json[core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();
        }

        Assert.False(config.GuiItem.BlockManagedAdvertisingDomains);
        var normal = Rules();
        Assert.DoesNotContain(host, normal.ToJsonString().Replace("\\\\.", "."));
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        var filtered = Rules();
        var target = Assert.Single(filtered, rule => rule!
            .ToJsonString().Replace("\\\\.", ".").Contains(host));
        string[] mediaAndLogin =
        [
            "youtube.com", "www.youtube.com", "youtubei.googleapis.com", "rr2---sn.googlevideo.com",
            "i.ytimg.com", "accounts.google.com", "amazon.com", "www.pubmatic.com",
        ];
        if (core == ECoreType.Xray)
        {
            Assert.Equal(Global.BlockTag, target!["outboundTag"]!.ToString());
            var domains = target["domain"]!.AsArray().Select(item => item!.ToString()).ToArray();
            Assert.All(domains, item => Assert.StartsWith("domain:", item));
            bool Matches(string name) => domains.Select(item => item[7..]).Any(domain =>
                name.Equals(domain, StringComparison.OrdinalIgnoreCase) || name.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
            Assert.True(Matches(host));
            Assert.True(Matches("a." + host));
            Assert.False(Matches("not" + host));
            Assert.False(Matches(host + ".example.org"));
            Assert.True(Matches("aax.amazon-adsystem.com"));
            Assert.True(Matches("ads.pubmatic.com"));
            Assert.All(mediaAndLogin, name => Assert.False(Matches(name), name));
        }
        else
        {
            Assert.Equal("reject", target!["action"]!.ToString());
            var patterns = target["domain_regex"]!.AsArray();
            bool Matches(string name) => patterns.Any(p => Regex.IsMatch(name, p!.ToString()));
            Assert.True(Matches(host));
            Assert.True(Matches("A." + host.ToUpperInvariant()));
            Assert.False(Matches("not" + host));
            Assert.False(Matches(host + ".example.org"));
            Assert.True(Matches("aax.amazon-adsystem.com"));
            Assert.True(Matches("ads.pubmatic.com"));
            Assert.All(mediaAndLogin, name => Assert.False(Matches(name), name));
        }

        filtered.Remove(target);
        Assert.True(JsonNode.DeepEquals(normal, filtered));
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ManagedRoutes_AddIndependentTrackerAndUdpRules(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, core);
        JsonArray Rules()
        {
            var result = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            Assert.True(result.Success, result.Msg);
            return JsonNode.Parse(result.Data!.ToString()!)![core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();
        }
        var normal = Rules();
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.BlockManagedUdp443 = true;
        var filtered = Rules();

        var trackerRule = Assert.Single(filtered, rule =>
            rule!.ToJsonString().Replace(@"\\.", ".").Contains("google-analytics.com"));
        Assert.DoesNotContain("doubleclick", trackerRule!.ToJsonString());
        var udp = Assert.Single(filtered, rule =>
            rule!["port"]?.ToJsonString() == (core == ECoreType.Xray ? "\"443\"" : "[443]") &&
            rule["network"]?.ToJsonString() == (core == ECoreType.Xray ? "\"udp\"" : "[\"udp\"]"));
        var routeAction = core == ECoreType.Xray ? "outboundTag" : "action";
        var expectedAction = core == ECoreType.Xray ? Global.BlockTag : "reject";
        Assert.Equal(expectedAction, trackerRule![routeAction]!.ToString());
        Assert.Equal(expectedAction, udp![routeAction]!.ToString());
        filtered.Remove(trackerRule);
        filtered.Remove(udp);
        Assert.True(JsonNode.DeepEquals(normal, filtered));
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void FullCustomTemplateDoesNotReceiveManagedModuleRules(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var property = core == ECoreType.Xray ? "routing" : "route";
        var context = CoreConfigTestFactory.CreateContext(config, node, core) with
        {
            FullConfigTemplate = new()
            {
                Enabled = true,
                Config = "{\"outbounds\":[],\"" + property + "\":{\"rules\":[]}}",
            },
        };
        JsonNode Render()
        {
            var generated = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            Assert.True(generated.Success, generated.Msg);
            return JsonNode.Parse((string)generated.Data!)!;
        }
        var original = Render();
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.BlockManagedUdp443 = true;
        Assert.True(JsonNode.DeepEquals(original, Render()));
        Assert.Equal(default, DesktopModuleManager.Instance.QualifiedRules(context));
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public async Task RawCustomRoute_IsUnchanged(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        node.ConfigType = EConfigType.Custom;
        node.Address = Path.GetTempFileName();
        var output = Path.GetTempFileName();
        try
        {
            var property = core == ECoreType.Xray ? "routing" : "route";
            var rule = core == ECoreType.Xray ? "{\"type\":\"field\",\"domain\":[\"domain:example.org\"],\"outboundTag\":\"direct\"}" :
                "{\"domain\":[\"example.org\"],\"outbound\":\"direct\"}";
            await File.WriteAllTextAsync(node.Address, "{\"inbounds\":[],\"" + property + "\":{\"rules\":[" + rule + "]}}", TestContext.Current.CancellationToken);
            var context = CoreConfigTestFactory.CreateContext(config, node, core);
            var original = await File.ReadAllBytesAsync(node.Address, TestContext.Current.CancellationToken);
            var normal = await CoreConfigHandler.GenerateClientConfig(context, output);
            Assert.True(normal.Success, normal.Msg);
            var baseline = JsonNode.Parse(await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken))![property];
            config.GuiItem.BlockManagedAdvertisingDomains = true;
            config.GuiItem.BlockManagedTrackingDomains = true;
            config.GuiItem.BlockManagedUdp443 = true;
            var filtered = await CoreConfigHandler.GenerateClientConfig(context, output);
            Assert.True(filtered.Success, filtered.Msg);
            Assert.True(JsonNode.DeepEquals(baseline, JsonNode.Parse(await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken))![property]));
            Assert.Equal(original, await File.ReadAllBytesAsync(node.Address, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(node.Address);
            File.Delete(output);
        }
    }
}
