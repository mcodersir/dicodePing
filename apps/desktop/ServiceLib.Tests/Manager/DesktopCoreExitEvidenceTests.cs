using ServiceLib.Manager;
using Xunit;

namespace ServiceLib.Tests.Manager;

public class DesktopCoreExitEvidenceTests
{
    [Fact]
    public void ReadyReceiptIdentifiesExactOwnerAndSessionOnce()
    {
        var gate = new DesktopCoreExitEvidence<object>();
        var owner = new object();
        gate.BeginPrimary(owner);
        Assert.True(gate.MarkReady(owner, 4, chainRunning: true));
        Assert.True(gate.MarkReady(owner, 4, chainRunning: true));
        Assert.False(gate.MarkReady(owner, 5, chainRunning: true));
        gate.BeginPrimary(owner);
        AssertNoReceipt(gate.ObservePrimaryExit(owner, 5), DesktopCoreExitKind.StalePrimary);

        var exit = gate.ObservePrimaryExit(owner, 4);
        Assert.Equal(DesktopCoreExitKind.ReadyPrimary, exit.Kind);
        var receipt = Assert.IsType<DesktopReadyPrimaryExit<object>>(exit.ReadyPrimary);
        Assert.Same(owner, receipt.Owner);
        Assert.Equal(4L, receipt.Session);
        AssertNoReceipt(gate.ObservePrimaryExit(owner, 4), DesktopCoreExitKind.DuplicatePrimary);
        Assert.False(gate.MarkReady(owner, 4, chainRunning: true));
    }

    [Fact]
    public void StartupExitCannotBecomeReadyRetroactively()
    {
        var gate = new DesktopCoreExitEvidence<object>();
        var owner = new object();
        gate.BeginPrimary(owner);
        Assert.False(gate.MarkReady(owner, 2, chainRunning: false));
        Assert.False(gate.MarkReady(owner, 0, chainRunning: true));
        AssertNoReceipt(gate.ObservePrimaryExit(owner, 1), DesktopCoreExitKind.StartingPrimary);
        Assert.False(gate.MarkReady(owner, 2, chainRunning: true));
        AssertNoReceipt(gate.ObservePrimaryExit(owner, 2), DesktopCoreExitKind.DuplicatePrimary);
    }

    [Fact]
    public void StopAndReplacementCannotBeClaimedByPreviousOwner()
    {
        var gate = new DesktopCoreExitEvidence<Owner>();
        var old = new Owner(42);
        var replacement = new Owner(42); // value equality is not process ownership
        gate.BeginPrimary(old);
        Assert.True(gate.MarkReady(old, 3, chainRunning: true));
        gate.RetirePrimary();
        AssertNoReceipt(gate.ObservePrimaryExit(old, 3), DesktopCoreExitKind.StalePrimary);
        gate.BeginPrimary(replacement);
        Assert.False(gate.MarkReady(old, 3, chainRunning: true));
        // Even if an outside caller presented the same numeric session,
        // old callbacks cannot consume the replacement's reference-bound receipt.
        Assert.True(gate.MarkReady(replacement, 3, chainRunning: true));
        AssertNoReceipt(gate.ObservePrimaryExit(old, 3), DesktopCoreExitKind.StalePrimary);
        Assert.Same(replacement, gate.ObservePrimaryExit(replacement, 3).ReadyPrimary?.Owner);
    }

    [Fact]
    public void DuplicateConcurrentNotificationsYieldASingleReceipt()
    {
        var gate = new DesktopCoreExitEvidence<object>();
        var owner = new object();
        gate.BeginPrimary(owner);
        Assert.True(gate.MarkReady(owner, 1, chainRunning: true));

        var results = new DesktopCoreExitObservation<object>[16];
        Parallel.For(0, results.Length, i => results[i] = gate.ObservePrimaryExit(owner, 1));
        Assert.Single(results, x => x.ReadyPrimary is not null);
        Assert.Equal(15, results.Count(x => x.Kind == DesktopCoreExitKind.DuplicatePrimary));
    }

    [Fact]
    public void BridgeObservationCannotCarryOrConsumePrimaryReceipt()
    {
        var gate = new DesktopCoreExitEvidence<object>();
        var owner = new object();
        gate.BeginPrimary(owner);
        Assert.True(gate.MarkReady(owner, 8, chainRunning: true));
        AssertNoReceipt(DesktopCoreExitObservation<object>.Bridge, DesktopCoreExitKind.Bridge);
        Assert.Equal(DesktopCoreExitKind.ReadyPrimary, gate.ObservePrimaryExit(owner, 8).Kind);
    }

    private static void AssertNoReceipt<T>(DesktopCoreExitObservation<T> exit, DesktopCoreExitKind kind) where T : class
    {
        Assert.Equal(kind, exit.Kind);
        Assert.Null(exit.ReadyPrimary);
    }

    private sealed record Owner(int ProcessId);
}
