using System.Text.Json;
using System.Text.Json.Nodes;
using ServiceLib.Enums;
using ServiceLib.Models.CoreConfigs;
using ServiceLib.Models.Dto;
using ServiceLib.Models.Entities;
using ServiceLib.Services.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.CoreConfig;

public sealed class DesktopManualRoutingGenerationTests
{
    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void NormalGeneratorCountsActualEmissionsAndOmitsDisabledAndUnsupportedRows(ECoreType core)
    {
        var ctx = Context(core,
            new() { Enabled = true, Domain = ["full:receipt-special.invalid"], Ip = ["192.0.2.0/24"], OutboundTag = Global.DirectTag },
            new() { Enabled = true, Port = "12345", OutboundTag = Global.BlockTag },
            new() { Enabled = true, OutboundTag = Global.DirectTag },
            new() { Enabled = false, Domain = ["full:disabled.invalid"], OutboundTag = Global.DirectTag },
            new() { Enabled = true, RuleType = ERuleType.DNS, Domain = ["full:dns.invalid"], OutboundTag = Global.DirectTag });
        var result = Generate(ctx);
        Assert.True(result.Success, result.Msg);
        var rules = OutputRules(result, core);
        Assert.Single(rules, r => r?.ToJsonString().Contains("receipt-special.invalid", StringComparison.Ordinal) == true);
        Assert.Single(rules, r => r?.ToJsonString().Contains("192.0.2.0/24", StringComparison.Ordinal) == true);
        Assert.Single(rules, r => r?.ToJsonString().Contains("12345", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(rules, r => r?.ToJsonString().Contains("disabled.invalid", StringComparison.Ordinal) == true);
        Assert.Equal(new DesktopManualRoutingGeneration(3, 2, 1, 3), result.ManualRoutingGeneration);
    }

    [Fact]
    public void SingboxResolverReemissionCountsTwoOutputsButOnlyOneSource()
    {
        var ctx = Context(ECoreType.sing_box, new RulesItem { Enabled = true, Ip = ["192.0.2.7"], OutboundTag = Global.DirectTag });
        ctx.AppConfig.RoutingBasicItem.DomainStrategy = Global.IPIfNonMatch;
        var result = Generate(ctx);
        Assert.True(result.Success, result.Msg);
        Assert.Equal(2, OutputRules(result, ECoreType.sing_box).Count(r =>
            r?.ToJsonString().Contains("192.0.2.7", StringComparison.Ordinal) == true));
        Assert.Equal(new DesktopManualRoutingGeneration(1, 1, 0, 2), result.ManualRoutingGeneration);
    }

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void EmptyAndExcludedSourceIsNotAnActiveRule(ECoreType core)
    {
        var ctx = Context(core, new RulesItem { Enabled = true, Process = ["private-TestOnly.exe"], OutboundTag = Global.DirectTag });
        var result = Generate(ctx);
        Assert.True(result.Success, result.Msg);
        Assert.Equal(new DesktopManualRoutingGeneration(0, 0, 0, 0), result.ManualRoutingGeneration);
        Assert.Null(Generate(ctx with { UseEntryHop = true }).ManualRoutingGeneration);
        Assert.Null(Generate(ctx with { IsTunEnabled = true }).ManualRoutingGeneration);
    }

    [Fact]
    public void TooManyRowsLeaveConfigurationSuccessfulButNoPartialReceipt()
    {
        var ctx = Context(ECoreType.Xray, Enumerable.Range(0, 257)
            .Select(_ => new RulesItem { Enabled = true, OutboundTag = Global.DirectTag }).ToArray());
        var result = Generate(ctx);
        Assert.True(result.Success, result.Msg);
        Assert.Null(result.ManualRoutingGeneration);
    }

    [Fact]
    public void ShapeMismatchRefusesEvidenceWithoutSubstitutingAnIdenticalDefault()
    {
        RulesItem4Ray recorded = new() { type = "field", port = "12345", outboundTag = Global.DirectTag };
        RulesItem4Ray unrelated = new() { type = "field", port = "12345", outboundTag = Global.DirectTag };
        var evidence = new DesktopManualRoutingGenerationBuilder<RulesItem4Ray>();
        evidence.Record(new RulesItem { Enabled = true }, [recorded], 0);
        evidence.ConfirmSourceRead();
        const string output = """{"routing":{"rules":[{"type":"field","port":"12345","outboundTag":"direct"}]}}""";
        Assert.Null(evidence.Finish([recorded], output.Replace("12345", "9999"), "routing"));
        Assert.Equal(new DesktopManualRoutingGeneration(1, 0, 1, 0), evidence.Finish([unrelated], output, "routing"));
    }

    private static CoreConfigContext Context(ECoreType core, params RulesItem[] rows)
    {
        var config = CoreConfigTestFactory.CreateConfig(core);
        var ctx = CoreConfigTestFactory.CreateContext(config, CoreConfigTestFactory.CreateVmessNode(core), core);
        ctx.RoutingItem!.RuleSet = JsonSerializer.Serialize(rows);
        CoreConfigTestFactory.BindAppManagerConfig(config);
        return ctx;
    }

    private static RetResult Generate(CoreConfigContext ctx) => ctx.RunCoreType == ECoreType.Xray
        ? new CoreConfigV2rayService(ctx).GenerateClientConfigContent()
        : new CoreConfigSingboxService(ctx).GenerateClientConfigContent();

    private static JsonArray OutputRules(RetResult result, ECoreType core) =>
        JsonNode.Parse((string)result.Data!)![core == ECoreType.Xray ? "routing" : "route"]!["rules"]!.AsArray();
}
