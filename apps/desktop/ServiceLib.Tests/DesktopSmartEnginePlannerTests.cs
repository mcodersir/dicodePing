using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopSmartEnginePlannerTests
{
    private static readonly DesktopModuleCapability Managed = new(EConfigType.VLESS, ECoreType.Xray, false, false);

    [Theory]
    [InlineData(DesktopSmartEngineProfile.Performance, null, null, false)]
    [InlineData(DesktopSmartEngineProfile.Balanced, true, null, true)]
    [InlineData(DesktopSmartEngineProfile.Security, true, true, true)]
    [InlineData(DesktopSmartEngineProfile.Stability, null, null, true)]
    [InlineData(DesktopSmartEngineProfile.Custom, null, null, null)]
    public void PresetsNameOnlyExistingOptionalCapabilities(
        DesktopSmartEngineProfile profile, bool? ads, bool? trackers, bool? check)
    {
        var proposal = DesktopSmartEnginePlanner.Preview(profile, new(false, false, true, true), Managed);

        Assert.Collection(proposal.Rows,
            row => { Assert.Equal(DesktopConnectionModule.Advertising, row.Module); Assert.Equal(ads, row.Requested); },
            row => { Assert.Equal(DesktopConnectionModule.Tracking, row.Module); Assert.Equal(trackers, row.Requested); },
            row => { Assert.Equal(DesktopConnectionModule.RouteCheck, row.Module); Assert.Equal(check, row.Requested); },
            row => { Assert.Equal(DesktopConnectionModule.Udp443, row.Module); Assert.Null(row.Requested); Assert.True(row.Saved); });
        Assert.All(proposal.Rows, row => Assert.Equal(DesktopSmartEngineEffectiveState.NotObserved, row.Effective));
        Assert.False(proposal.ReconnectAutomatically);
    }

    [Theory]
    [InlineData(null, ECoreType.Xray, false, false, DesktopModuleCompatibility.NoSelection)]
    [InlineData(EConfigType.Custom, ECoreType.Xray, false, false, DesktopModuleCompatibility.ImportedJson)]
    [InlineData(EConfigType.VLESS, ECoreType.sing_box, true, false, DesktopModuleCompatibility.ImportedJson)]
    [InlineData(EConfigType.ProxyChain, ECoreType.Xray, false, false, DesktopModuleCompatibility.ComplexRoute)]
    [InlineData(EConfigType.VLESS, ECoreType.mihomo, false, false, DesktopModuleCompatibility.OtherCore)]
    [InlineData(EConfigType.VLESS, ECoreType.Xray, false, true, DesktopModuleCompatibility.UnknownContext)]
    public void IncompatibleRoutesKeepRequestsVisibleWithoutAnyChange(
        EConfigType? profile, ECoreType core, bool template, bool unknown, DesktopModuleCompatibility reason)
    {
        var proposal = DesktopSmartEnginePlanner.Preview(DesktopSmartEngineProfile.Security, default,
            new DesktopModuleCapability(profile, core, false, template, unknown));

        Assert.True(Row(proposal, DesktopConnectionModule.Advertising).Requested);
        Assert.All(proposal.Rows, row =>
        {
            Assert.Equal(reason, row.Compatibility);
            Assert.Null(row.EligibleChange);
            Assert.Equal(DesktopSmartEngineTiming.None, row.Timing);
        });
    }

    [Fact]
    public void GeneratedSingBoxTunReportsAlreadyEnforcedWithoutClaimingLiveState()
    {
        var proposal = DesktopSmartEnginePlanner.Preview(DesktopSmartEngineProfile.Security,
            new(Advertising: true, Tracking: false, RouteCheck: false, Udp443: false),
            new DesktopModuleCapability(EConfigType.VLESS, ECoreType.sing_box, true, false));

        Assert.Null(Row(proposal, DesktopConnectionModule.Advertising).EligibleChange);
        Assert.True(Row(proposal, DesktopConnectionModule.Tracking).EligibleChange);
        Assert.Equal(DesktopSmartEngineTiming.NextGeneratedConnection, Row(proposal, DesktopConnectionModule.Tracking).Timing);
        Assert.Equal(DesktopSmartEngineTiming.NextRouteReady, Row(proposal, DesktopConnectionModule.RouteCheck).Timing);
        var udp = Row(proposal, DesktopConnectionModule.Udp443);
        Assert.Equal(DesktopModuleCompatibility.AlreadyEnforced, udp.Compatibility);
        Assert.False(udp.Saved);
        Assert.Null(udp.EligibleChange);
        Assert.Equal(DesktopSmartEngineEffectiveState.NotObserved, udp.Effective);
        Assert.True(proposal.RequiresNewConnectionToTakeEffect);
        Assert.False(proposal.ReconnectAutomatically);
    }

    [Fact]
    public void PerformancePreviewsOnlyOptionalCheckAndCustomKeepsAllSavedChoices()
    {
        var saved = new DesktopSmartEnginePreferences(true, true, true, true);
        var performance = DesktopSmartEnginePlanner.Preview(DesktopSmartEngineProfile.Performance, saved, Managed);
        var change = Assert.Single(performance.Rows, row => row.EligibleChange.HasValue);
        Assert.Equal(DesktopConnectionModule.RouteCheck, change.Module);
        Assert.False(change.EligibleChange);
        Assert.Equal(DesktopSmartEngineTiming.NextRouteReady, change.Timing);
        Assert.False(performance.RequiresNewConnectionToTakeEffect);

        var custom = DesktopSmartEnginePlanner.Preview(DesktopSmartEngineProfile.Custom, saved, Managed);
        Assert.All(custom.Rows, row =>
        {
            Assert.True(row.Saved);
            Assert.Null(row.Requested);
            Assert.Null(row.EligibleChange);
        });
        Assert.False(custom.RequiresNewConnectionToTakeEffect);
        Assert.False(custom.ReconnectAutomatically);
    }

    [Fact]
    public void UndefinedProfileCannotProduceAProposal() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DesktopSmartEnginePlanner.Preview((DesktopSmartEngineProfile)99, default, Managed));

    private static DesktopSmartEngineProposalRow Row(DesktopSmartEngineProposal proposal, DesktopConnectionModule module) =>
        Assert.Single(proposal.Rows, row => row.Module == module);
}
