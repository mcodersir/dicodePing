using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Services;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

public class ManagedConnectionAdBlockTests
{
    [Theory]
    [InlineData(false, 0, false, DesktopManagedFilterConfiguration.NotRequested)]
    [InlineData(true, 0, false, DesktopManagedFilterConfiguration.RuleIncluded)]
    [InlineData(true, ManagedFilterExceptions.TrackingMask, false, DesktopManagedFilterConfiguration.AllFamiliesExcepted)]
    [InlineData(true, 0, true, DesktopManagedFilterConfiguration.Unknown)]
    public void TrackingReceiptMatchesGeneratedXrayRule(
        bool enabled, int exceptions, bool tun, DesktopManagedFilterConfiguration expected)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.BlockManagedTrackingDomains = enabled;
        config.GuiItem.ManagedFilterExceptionMask = exceptions;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with { IsTunEnabled = tun };

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        Assert.Equal(expected, result.ManagedFilterStartup.Tracking);
        if (!tun)
        {
            var rules = JsonNode.Parse((string)result.Data!)!["routing"]!["rules"]!.AsArray();
            Assert.Equal(expected == DesktopManagedFilterConfiguration.RuleIncluded, rules.Any(rule =>
                rule?["outboundTag"]?.GetValue<string>() == Global.BlockTag &&
                rule?["domain"] is JsonArray domains && domains.Any(domain =>
                    domain?.GetValue<string>() == "domain:app-measurement.com")));
        }
    }

    [Theory]
    [InlineData(false, 0, false, DesktopManagedFilterConfiguration.NotRequested)]
    [InlineData(true, 0, false, DesktopManagedFilterConfiguration.RuleIncluded)]
    [InlineData(true, ManagedFilterExceptions.AdvertisingMask, false, DesktopManagedFilterConfiguration.AllFamiliesExcepted)]
    [InlineData(true, ManagedFilterExceptions.TrackingMask, false, DesktopManagedFilterConfiguration.RuleIncluded)]
    [InlineData(true, 0, true, DesktopManagedFilterConfiguration.Unknown)]
    public void AdvertisingReceiptMatchesGeneratedXrayRule(
        bool enabled, int exceptions, bool tun, DesktopManagedFilterConfiguration expected)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.BlockManagedAdvertisingDomains = enabled;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.ManagedFilterExceptionMask = exceptions;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with { IsTunEnabled = tun };

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        Assert.Equal(expected, result.ManagedFilterStartup.Advertising);
        if (!tun)
        {
            var rules = JsonNode.Parse((string)result.Data!)!["routing"]!["rules"]!.AsArray();
            Assert.Equal(expected == DesktopManagedFilterConfiguration.RuleIncluded, rules.Any(rule =>
                rule?["outboundTag"]?.GetValue<string>() == Global.BlockTag &&
                rule?["domain"] is JsonArray domains && domains.Any(domain =>
                    domain?.GetValue<string>() == "domain:doubleclick.net")));
            Assert.Equal(exceptions == ManagedFilterExceptions.TrackingMask
                ? DesktopManagedFilterConfiguration.AllFamiliesExcepted
                : DesktopManagedFilterConfiguration.RuleIncluded, result.ManagedFilterStartup.Tracking);
        }
    }

    [Fact]
    public void UserAuthoredAdvertisingRuleDoesNotCountAsManagedStartupEvidence()
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.ManagedFilterExceptionMask = ManagedFilterExceptions.AdvertisingMask;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        context.RoutingItem!.RuleSet =
            """[{"type":"field","enabled":true,"outboundTag":"block","domain":["domain:doubleclick.net"]}]""";

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var rules = JsonNode.Parse((string)result.Data!)!["routing"]!["rules"]!.AsArray();
        Assert.Contains(rules, rule => rule?["outboundTag"]?.GetValue<string>() == Global.BlockTag &&
            rule?["domain"] is JsonArray domains && domains.Any(domain =>
                domain?.GetValue<string>() == "domain:doubleclick.net"));
        Assert.Equal(DesktopManagedFilterConfiguration.AllFamiliesExcepted, result.ManagedFilterStartup.Advertising);
    }

    [Theory]
    [InlineData(false, false, false, DesktopManagedFilterConfiguration.NotRequested)]
    [InlineData(false, false, true, DesktopManagedFilterConfiguration.NotRequested)]
    [InlineData(true, false, false, DesktopManagedFilterConfiguration.RuleIncluded)]
    [InlineData(true, false, true, DesktopManagedFilterConfiguration.RuleIncluded)]
    [InlineData(true, true, false, DesktopManagedFilterConfiguration.Unknown)]
    [InlineData(false, true, false, DesktopManagedFilterConfiguration.Unknown)]
    public void UdpReceiptTracksOnlyTheAppRuleInTheQualifiedStartupConfig(bool enabled, bool tun, bool userRule,
        DesktopManagedFilterConfiguration expected)
    {
        var config = CoreConfigTestFactory.CreateConfig();
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        config.GuiItem.BlockManagedUdp443 = enabled;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray) with { IsTunEnabled = tun };
        if (userRule)
            context.RoutingItem!.RuleSet =
                """[{"type":"field","enabled":true,"outboundTag":"block","network":"udp","port":"443"}]""";

        var result = new CoreConfigV2rayService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        Assert.Equal(expected, result.ManagedFilterStartup.Udp443);
        if (!tun)
        {
            var rules = JsonNode.Parse((string)result.Data!)!["routing"]!["rules"]!.AsArray();
            Assert.Equal((enabled ? 1 : 0) + (userRule ? 1 : 0), rules.Count(rule =>
                rule?["outboundTag"]?.GetValue<string>() == Global.BlockTag &&
                rule?["network"]?.GetValue<string>() == "udp" && rule?["port"]?.GetValue<string>() == "443"));
        }
    }

    [Fact]
    public void ManagedFilterReceiptRequiresTheExactReadyCoreOwnerAndSession()
    {
        var owner = new object();
        var state = new DesktopManagedFilterStartupState(
            DesktopManagedFilterConfiguration.AllFamiliesExcepted, DesktopManagedFilterConfiguration.RuleIncluded,
            DesktopManagedFilterConfiguration.RuleIncluded);
        var receipt = new DesktopManagedFilterSessionReceipt<object>(owner, 12, state);
        Assert.Equal(state, receipt.Read(owner, 12, ready: true));
        Assert.Equal(default, receipt.Read(owner, 12, ready: false));
        Assert.Equal(default, receipt.Read(new object(), 12, ready: true));
        Assert.Equal(default, receipt.Read(owner, 13, ready: true));
        Assert.Equal(default, receipt.Read(null, 12, ready: true));
    }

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
    public void ExceptionsSubtractOnlyCanonicalFamiliesWithoutChangingOtherRules(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, core);
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.BlockManagedUdp443 = true;
        config.RoutingBasicItem.DomainFilterList = ["doubleclick.net"];
        config.RoutingBasicItem.DomainFilterMode = "except";
        var domainsProperty = core == ECoreType.Xray ? "domain" : "domain_regex";
        JsonArray Rules()
        {
            var result = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            Assert.True(result.Success, result.Msg);
            return JsonNode.Parse((string)result.Data!)![core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();
        }
        var original = Rules();
        var ads = ManagedFilterExceptions.Families.Where(f => !f.Tracking).Select(f => f.Domain).ToArray();
        var trackers = ManagedFilterExceptions.Families.Where(f => f.Tracking).Select(f => f.Domain).ToArray();
        Assert.Equal(new[]
        {
            "aax.amazon-adsystem.com", "adnxs.com", "ads.pubmatic.com", "adservice.google.com",
            "adsrvr.org", "doubleclick.net", "googleadservices.com", "googlesyndication.com",
            "app-measurement.com", "browser-intake-datadoghq.com", "google-analytics.com",
            "hotjar.io", "metrics.icloud.com", "segment.io",
        }, ManagedFilterExceptions.Families.Select(f => f.Domain));
        Assert.Equal(Enumerable.Range(0, 14).Select(i => 1 << i), ManagedFilterExceptions.Families.Select(f => f.Mask));

        foreach (var mask in new[] { 0, 32, 1024, 255, 16128, 16383 })
        {
            config.GuiItem.ManagedFilterExceptionMask = mask;
            var expected = (JsonArray)original.DeepClone();
            foreach (var group in new[] { (Domains: ads, Convert: 0), (Domains: trackers, Convert: 8) })
            {
                var rule = Assert.Single(expected, row => row?[domainsProperty] is JsonArray values &&
                    values.Count == group.Domains.Length && ValuesContain(values, group.Domains[0]))!;
                var list = rule[domainsProperty]!.AsArray();
                for (var i = group.Domains.Length - 1; i >= 0; i--)
                    if ((mask & (1 << (i + group.Convert))) != 0) list.RemoveAt(i);
                if (list.Count == 0) expected.Remove(rule);
            }
            Assert.True(JsonNode.DeepEquals(expected, Rules()), $"Unexpected rule changes for mask {mask}");
        }

        config.GuiItem.ManagedFilterExceptionMask = 32;
        config.GuiItem.BlockManagedAdvertisingDomains = false;
        Assert.DoesNotContain(Rules(), row => row?[domainsProperty] is JsonArray values && ValuesContain(values, ads[0]));
        Assert.Contains(Rules(), row => row?[domainsProperty] is JsonArray values && ValuesContain(values, trackers[0]));
        Assert.False(ManagedFilterExceptions.IsValid(16384));

        static bool ValuesContain(JsonArray values, string host) => values.Any(item =>
            item!.GetValue<string>().Replace(@"\.", ".").Contains(host, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ExcludingAllFamiliesDoesNotRemoveMandatoryTunUdpProtection(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.TunModeItem.EnableTun = true;
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, core);
        JsonArray Render()
        {
            var generated = core == ECoreType.Xray
                ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
                : new CoreConfigSingboxService(context).GenerateClientConfigContent();
            Assert.True(generated.Success, generated.Msg);
            return JsonNode.Parse((string)generated.Data!)![core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();
        }
        var original = Render();
        Assert.Contains(original, row => row?["port"]?.ToJsonString() == (core == ECoreType.Xray ? "\"443\"" : "[443]") &&
            row["network"]?.ToJsonString() == (core == ECoreType.Xray ? "\"udp\"" : "[\"udp\"]") &&
            row[core == ECoreType.Xray ? "outboundTag" : "action"]?.GetValue<string>() ==
                (core == ECoreType.Xray ? Global.BlockTag : "reject"));
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.BlockManagedUdp443 = true;
        config.GuiItem.ManagedFilterExceptionMask = ManagedFilterExceptions.FullMask;
        Assert.True(JsonNode.DeepEquals(original, Render()));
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
            Assert.Equal(default, generated.ManagedFilterStartup);
            return JsonNode.Parse((string)generated.Data!)!;
        }
        var original = Render();
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.BlockManagedUdp443 = true;
        Assert.True(JsonNode.DeepEquals(original, Render()));
        config.GuiItem.ManagedFilterExceptionMask = ManagedFilterExceptions.FullMask;
        Assert.True(JsonNode.DeepEquals(original, Render()));
        Assert.Equal(default, DesktopModuleManager.Instance.QualifiedRules(context, out _));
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
            config.GuiItem.ManagedFilterExceptionMask = ManagedFilterExceptions.FullMask;
            var filtered = await CoreConfigHandler.GenerateClientConfig(context, output);
            Assert.True(filtered.Success, filtered.Msg);
            Assert.Equal(default, normal.ManagedFilterStartup);
            Assert.Equal(default, filtered.ManagedFilterStartup);
            Assert.True(JsonNode.DeepEquals(baseline, JsonNode.Parse(await File.ReadAllTextAsync(output, TestContext.Current.CancellationToken))![property]));
            Assert.Equal(original, await File.ReadAllBytesAsync(node.Address, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(node.Address);
            File.Delete(output);
        }
    }

    [Theory]
    [InlineData(ECoreType.Xray, false)]
    [InlineData(ECoreType.Xray, true)]
    [InlineData(ECoreType.sing_box, false)]
    [InlineData(ECoreType.sing_box, true)]
    public void IranSmartRouting_EmitsDirectRoutingAndDirectDnsBeforeCatchAllRules(ECoreType core, bool enableTun)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.TunModeItem.EnableTun = enableTun;
        config.GuiItem.EnableIranSmartRouting = true;
        var node = CoreConfigTestFactory.CreateVmessNode(core);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var context = CoreConfigTestFactory.CreateContext(config, node, core) with
        {
            RoutingItem = new RoutingItem
            {
                Id = "catchall-proxy",
                Enabled = true,
                RuleSet = JsonUtils.Serialize(new List<RulesItem>
                {
                    new()
                    {
                        Id = "proxy-all-ip",
                        Enabled = true,
                        OutboundTag = Global.ProxyTag,
                        Ip = ["0.0.0.0/0"],
                    },
                }),
            },
        };

        var result = core == ECoreType.Xray
            ? new CoreConfigV2rayService(context).GenerateClientConfigContent()
            : new CoreConfigSingboxService(context).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        var root = JsonNode.Parse((string)result.Data!)!;
        var rules = root[core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();

        if (core == ECoreType.Xray)
        {
            var iranRuleIndex = rules
                .Select((r, idx) => (r, idx))
                .First(x => x.r?["outboundTag"]?.GetValue<string>() == Global.DirectTag &&
                            x.r?["domain"]?.AsArray().Any(d => d?.GetValue<string>() == "domain:ir") == true)
                .idx;
            var catchAllIndex = rules
                .Select((r, idx) => (r, idx))
                .First(x => x.r?["outboundTag"]?.GetValue<string>() == Global.ProxyTag &&
                            x.r?["ip"]?.AsArray().Any(ip => ip?.GetValue<string>() == "0.0.0.0/0") == true)
                .idx;
            Assert.True(iranRuleIndex < catchAllIndex, $"Expected Iran rule ({iranRuleIndex}) before catch-all ({catchAllIndex})");

            var dnsServers = root["dns"]!["servers"]!.AsArray();
            Assert.Contains(dnsServers, s =>
                s?["tag"]?.GetValue<string>()?.StartsWith(Global.DirectDnsTag, StringComparison.Ordinal) == true &&
                s["domains"]?.AsArray().Any(d => d?.GetValue<string>() == "domain:ir") == true);
        }
        else
        {
            var iranRuleIndex = rules
                .Select((r, idx) => (r, idx))
                .First(x => x.r?["outbound"]?.GetValue<string>() == Global.DirectTag &&
                            x.r?["domain_suffix"]?.AsArray().Any(d => d?.GetValue<string>() == ".ir") == true)
                .idx;
            var catchAllIndex = rules
                .Select((r, idx) => (r, idx))
                .First(x => x.r?["outbound"]?.GetValue<string>() == Global.ProxyTag &&
                            x.r?["ip_cidr"]?.AsArray().Any(ip => ip?.GetValue<string>() == "0.0.0.0/0") == true)
                .idx;
            Assert.True(iranRuleIndex < catchAllIndex, $"Expected Iran rule ({iranRuleIndex}) before catch-all ({catchAllIndex})");

            var dnsRules = root["dns"]!["rules"]!.AsArray();
            Assert.Contains(dnsRules, r =>
                r?["domain_suffix"]?.AsArray().Any(d => d?.GetValue<string>() == ".ir") == true &&
                (r["server"]?.GetValue<string>()?.StartsWith("direct", StringComparison.OrdinalIgnoreCase) == true ||
                 r["tag"]?.GetValue<string>()?.Contains("direct", StringComparison.OrdinalIgnoreCase) == true));
        }
    }

    [Fact]
    public async Task Clash_IranSmartRouting_PrependsDirectRulesWhenNonFox()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.mihomo);
        config.GuiItem.EnableIranSmartRouting = true;
        CoreConfigTestFactory.BindAppManagerConfig(config);

        var tempYaml = Path.GetTempFileName();
        var outYaml = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempYaml, "proxies:\n  - name: p1\n    type: socks5\n    server: 1.2.3.4\n    port: 1080\nproxy-groups:\n  - name: PROXY\n    type: select\n    proxies:\n      - p1\nrules:\n  - MATCH,PROXY\n", TestContext.Current.CancellationToken);
            var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.mihomo);
            node.ConfigType = EConfigType.Custom;
            node.Address = tempYaml;

            var res = await new CoreConfigClashService(config, false).GenerateClientCustomConfig(node, outYaml);
            Assert.True(res.Success, res.Msg);
            var generated = await File.ReadAllTextAsync(outYaml, TestContext.Current.CancellationToken);
            Assert.Contains("DOMAIN-SUFFIX,ir,direct", generated);
            Assert.Contains("DOMAIN-SUFFIX,digikala.com,direct", generated);
        }
        finally
        {
            File.Delete(tempYaml);
            File.Delete(outYaml);
        }
    }
}
