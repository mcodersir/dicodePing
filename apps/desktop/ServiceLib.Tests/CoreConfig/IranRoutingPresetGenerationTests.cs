using System.Text.Json.Nodes;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Models.CoreConfigs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

// The existing preset can be the fresh-install default. These checks cover
// the selected preset and explicit edits, not a new opt-in or traffic claim.
public sealed class IranRoutingPresetGenerationTests
{
    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void EmbeddedIranRulesKeepRegionalAndPrivateSelectorsDirectAndOtherTrafficProxy(ECoreType core)
    {
        var ctx = Context(core);
        var original = ctx.RoutingItem!.RuleSet;
        var document = Generate(ctx);
        var rules = Rules(document, core);

        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "IranDomain"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "IranSite"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "IranIp"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "PrivateDomain"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "PrivateIp"));
        Assert.DoesNotContain(rules, r => r?["port"]?.ToJsonString() == "\"0-65535\"");
        var firstRegional = Find(rules, r => Direct(r, core) && Matches(r, core, "IranDomain"));
        var privateIp = Find(rules, r => Direct(r, core) && Matches(r, core, "PrivateIp"));
        var privateDomain = Find(rules, r => Direct(r, core) && Matches(r, core, "PrivateDomain"));
        var ads = Find(rules, r => core == ECoreType.Xray
            ? r?["outboundTag"]?.GetValue<string>() == Global.BlockTag && Contains(r, "domain", "geosite:category-ads-all")
            : r?["action"]?.GetValue<string>() == "reject" && Contains(r, "rule_set", "geosite-category-ads-all"));
        Assert.InRange(privateIp, 0, firstRegional - 1);
        Assert.InRange(privateDomain, 0, firstRegional - 1);
        Assert.InRange(ads, 0, firstRegional - 1);

        if (core == ECoreType.sing_box)
        {
            Assert.Equal(Global.ProxyTag, document["route"]!["final"]!.GetValue<string>());
            var referenced = document["route"]!["rule_set"]!.AsArray();
            Assert.Contains(referenced, r => r?["tag"]?.GetValue<string>() == "geoip-ir");
            Assert.Contains(referenced, r => r?["tag"]?.GetValue<string>() == "geosite-category-ir");
        }
        else
        {
            Assert.Equal(Global.ProxyTag, document["outbounds"]![0]!["tag"]!.GetValue<string>());
        }
        Assert.Equal(original, ctx.RoutingItem.RuleSet);
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ExplicitUserDisabledIranSelectorsAreNotReintroduced(ECoreType core)
    {
        var ctx = Context(core);
        var parsed = JsonUtils.Deserialize<List<RulesItem>>(ctx.RoutingItem!.RuleSet)!;
        foreach (var item in parsed.Where(r => r.Domain?.Contains("domain:ir") == true || r.Ip?.Contains("geoip:ir") == true))
        {
            item.Enabled = false;
        }
        ctx.RoutingItem.RuleSet = JsonUtils.Serialize(parsed);
        var selected = ctx.RoutingItem.RuleSet;
        var rules = Rules(Generate(ctx), core);

        Assert.DoesNotContain(rules, r => Matches(r, core, "IranDomain") || Matches(r, core, "IranSite") ||
            Matches(r, core, "IranIp"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "PrivateDomain"));
        Assert.Contains(rules, r => Direct(r, core) && Matches(r, core, "PrivateIp"));
        Assert.Equal(selected, ctx.RoutingItem.RuleSet);
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void SeparatelySelectedRuleSetDoesNotGainIranSelectors(ECoreType core)
    {
        var ctx = Context(core);
        ctx.RoutingItem!.RuleSet = "[]";
        Assert.DoesNotContain(Rules(Generate(ctx), core), r =>
            Matches(r, core, "IranDomain") || Matches(r, core, "IranSite") || Matches(r, core, "IranIp"));
    }

    private static int Find(JsonArray rules, Func<JsonNode?, bool> match)
    {
        for (var i = 0; i < rules.Count; i++)
        {
            if (match(rules[i])) return i;
        }
        return -1;
    }

    private static CoreConfigContext Context(ECoreType core)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        var ctx = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(core), core);
        ctx.RoutingItem!.RuleSet = EmbedUtils.GetEmbedText(Global.CustomRoutingFileName + "white_iran");
        Assert.False(string.IsNullOrEmpty(ctx.RoutingItem.RuleSet));
        CoreConfigTestFactory.BindAppManagerConfig(config);
        return ctx;
    }

    private static JsonNode Generate(CoreConfigContext ctx)
    {
        RetResult result = ctx.RunCoreType == ECoreType.Xray
            ? new CoreConfigV2rayService(ctx).GenerateClientConfigContent()
            : new CoreConfigSingboxService(ctx).GenerateClientConfigContent();
        Assert.True(result.Success, result.Msg);
        return JsonNode.Parse(Assert.IsType<string>(result.Data))!;
    }

    private static JsonArray Rules(JsonNode document, ECoreType core) =>
        document[core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();

    private static bool Direct(JsonNode? rule, ECoreType core) =>
        rule?[core == ECoreType.Xray ? "outboundTag" : "outbound"]?.GetValue<string>() == Global.DirectTag;

    private static bool Contains(JsonNode? node, string key, string value) =>
        node?[key] is JsonArray array && array.Any(x => x?.GetValue<string>() == value);

    private static bool Matches(JsonNode? rule, ECoreType core, string selector) => (core, selector) switch
    {
        (ECoreType.Xray, "IranDomain") => Contains(rule, "domain", "domain:ir"),
        (ECoreType.Xray, "IranSite") => Contains(rule, "domain", "geosite:category-ir"),
        (ECoreType.Xray, "IranIp") => Contains(rule, "ip", "geoip:ir"),
        (ECoreType.Xray, "PrivateDomain") => Contains(rule, "domain", "geosite:private"),
        (ECoreType.Xray, "PrivateIp") => Contains(rule, "ip", "geoip:private"),
        (_, "IranDomain") => Contains(rule, "domain_suffix", "ir"),
        (_, "IranSite") => Contains(rule, "rule_set", "geosite-category-ir"),
        (_, "IranIp") => Contains(rule, "rule_set", "geoip-ir"),
        (_, "PrivateDomain") => Contains(rule, "rule_set", "geosite-private"),
        (_, "PrivateIp") => rule?["ip_is_private"]?.GetValue<bool>() == true,
        _ => false,
    };
}
