using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxOwnedWindowsPreVpnGateTests
{
    [Fact]
    public async Task PreparationRejectsBusyOrConnectedAndExcludesVpnMutationUntilClosed()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var gate = new FoxOwnedWindowsPreVpnGate();
        Assert.Null(gate.TryBeginPreparation(() => false, cancellation));
        using (var starting = await gate.EnterVpnMutationAsync(cancellation))
        {
            Assert.True(starting.IsHeld);
            Assert.Null(gate.TryBeginPreparation(() => throw new Exception("should not inspect state yet"), cancellation));
        }

        var preparation = Assert.IsType<FoxOwnedWindowsPreVpnGate.Lease>(gate.TryBeginPreparation(() => true, cancellation));
        using (preparation)
        {
            var starting = gate.EnterVpnMutationAsync(cancellation);
            Assert.False(starting.IsCompleted);
            await preparation.RevokeAsync();
            Assert.False(preparation.IsHeld);
            Assert.True(preparation.Cancellation.IsCancellationRequested);
            Assert.False(starting.IsCompleted); // Win child still owns cleanup window.
            preparation.Dispose();
            using var owned = await starting.WaitAsync(TimeSpan.FromSeconds(2), cancellation);
            Assert.True(owned.IsHeld);
        }
        using var next = gate.TryBeginPreparation(() => true, cancellation);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task CancellationFailureAndDoubleDisposeNeverLeakOrReopenTheGate()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var gate = new FoxOwnedWindowsPreVpnGate();
        Assert.Throws<InvalidOperationException>(() => gate.TryBeginPreparation(() => throw new InvalidOperationException(), cancellation));
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var preparation = Assert.IsType<FoxOwnedWindowsPreVpnGate.Lease>(gate.TryBeginPreparation(() => true, owner.Token));
        using (preparation)
        {
            owner.Cancel();
            Assert.False(preparation.IsHeld);
            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var start = gate.EnterVpnMutationAsync(waiting.Token);
            waiting.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
            Assert.Null(gate.TryBeginPreparation(() => true, cancellation));
        }
        using var current = await gate.EnterVpnMutationAsync(cancellation);
        preparation.Dispose();
        Assert.True(current.IsHeld);
        Assert.Null(gate.TryBeginPreparation(() => true, cancellation));
    }
}
