using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.CoreConfigs;
using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.Manager;

public class DesktopPreparedPrimaryConfigTests
{
    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public async Task SameIdEditAndSelectionAbaCannotMatchThePreparedBytes(ECoreType core)
    {
        const string id = "primary-test";
        var config = CoreConfigTestFactory.CreateConfig(core);
        config.TunModeItem.EnableTun = false;
        config.IndexId = id;
        CoreConfigTestFactory.BindAppManagerConfig(config);
        var source = Context("127.0.0.1");
        var generated = await CoreConfigHandler.GenerateClientConfig(source, fileName: null);
        Assert.True(generated.Success, generated.Msg);
        var original = Assert.IsType<string>(generated.Data);
        var emitted = core == ECoreType.sing_box
            ? DesktopPreparedPrimaryConfig.PrepareSingBoxLaunchText(original) : original;
        Assert.NotNull(emitted);
        var witness = DesktopPreparedPrimaryConfig.Capture(source, core, emitted, config);
        Assert.NotNull(witness);
        Assert.True(await witness.MatchesCandidateAsync(Context("127.0.0.1"), null, () => config));
        Assert.False(await witness.MatchesCandidateAsync(Context("127.0.0.2"), null, () => config));
        Assert.False(await witness.MatchesCandidateAsync(source, source, () => config));
        Assert.False(await witness.MatchesCandidateAsync(source with { UseEntryHop = true }, null, () => config));
        Assert.False(await witness.MatchesCandidateAsync(source with { IsTunEnabled = true }, null, () => config));

        var gate = new DesktopCoreExitEvidence<object>();
        var owner = new object();
        gate.BeginPrimary(owner);
        Assert.True(gate.MarkReady(owner, 1, chainRunning: true, witness));
        Assert.Null(gate.ObservePrimaryExit(new object(), 1).ReadyPrimary);
        Assert.Null(gate.ObservePrimaryExit(owner, 2).ReadyPrimary);
        Assert.Same(witness, gate.ObservePrimaryExit(owner, 1).ReadyPrimary?.PreparedConfig);
        Assert.Null(gate.ObservePrimaryExit(owner, 1).ReadyPrimary);

        var replacement = CoreConfigTestFactory.CreateConfig(core);
        replacement.IndexId = id;
        Assert.False(await witness.MatchesCandidateAsync(source, null, () => replacement));
        config.IndexId = "different-profile";
        config.IndexId = id;
        Assert.False(await witness.MatchesCandidateAsync(Context("127.0.0.1"), null, () => config));
        Assert.Null(DesktopPreparedPrimaryConfig.Capture(source, core, emitted, config));

        CoreConfigContext Context(string server)
        {
            var node = CoreConfigTestFactory.CreateVmessNode(core, id);
            node.Address = server;
            node.Password = "913813f7-22f6-4b2f-8045-534e8cedd651";
            return CoreConfigTestFactory.CreateContext(config, node, core) with { OriginalActiveSelection = config.ReadActiveSelection() };
        }
    }

    [Fact]
    public void CaptureRejectsMissingProofInvalidUtf8OversizeAndWrongCore()
    {
        var config = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        config.TunModeItem.EnableTun = false;
        var node = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray);
        config.IndexId = node.IndexId;
        var context = CoreConfigTestFactory.CreateContext(config, node, ECoreType.Xray);
        Assert.Null(DesktopPreparedPrimaryConfig.Capture(context, ECoreType.Xray, "{}", config));
        context = context with { OriginalActiveSelection = config.ReadActiveSelection() };
        Assert.Null(DesktopPreparedPrimaryConfig.Capture(context, ECoreType.sing_box, "{}", config));
        Assert.Null(DesktopPreparedPrimaryConfig.Capture(context, ECoreType.Xray, "\uD800", config));
        Assert.Null(DesktopPreparedPrimaryConfig.Capture(context, ECoreType.Xray, new string('é', 525_000), config));
        Assert.NotNull(DesktopPreparedPrimaryConfig.Capture(context, ECoreType.Xray, "{}", config));
    }
}
