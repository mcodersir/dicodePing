using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxOwnedWindowsPreVpnGateTests
{
    [Fact]
    public async Task PreparationRejectsBusyOrConnectedAndExcludesVpnMutationUntilClosed()
    {
        var gate = new FoxOwnedWindowsPreVpnGate();
        Assert.Null(gate.TryBeginPreparation(() => false));
        using (var starting = await gate.EnterVpnMutationAsync())
        {
            Assert.True(starting.IsHeld);
            Assert.Null(gate.TryBeginPreparation(() => throw new Exception("should not inspect state yet")));
        }

        var preparation = Assert.IsType<FoxOwnedWindowsPreVpnGate.Lease>(gate.TryBeginPreparation(() => true));
        using (preparation)
        {
            var starting = gate.EnterVpnMutationAsync();
            Assert.False(starting.IsCompleted);
            await preparation.RevokeAsync();
            Assert.False(preparation.IsHeld);
            Assert.True(preparation.Cancellation.IsCancellationRequested);
            Assert.False(starting.IsCompleted); // Win child still owns cleanup window.
            preparation.Dispose();
            using var owned = await starting.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(owned.IsHeld);
        }
        using var next = gate.TryBeginPreparation(() => true);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task CancellationFailureAndDoubleDisposeNeverLeakOrReopenTheGate()
    {
        var gate = new FoxOwnedWindowsPreVpnGate();
        Assert.Throws<InvalidOperationException>(() => gate.TryBeginPreparation(() => throw new InvalidOperationException()));
        using var owner = new CancellationTokenSource();
        var preparation = Assert.IsType<FoxOwnedWindowsPreVpnGate.Lease>(gate.TryBeginPreparation(() => true, owner.Token));
        using (preparation)
        {
            owner.Cancel();
            Assert.False(preparation.IsHeld);
            using var waiting = new CancellationTokenSource();
            var start = gate.EnterVpnMutationAsync(waiting.Token);
            waiting.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start);
            Assert.Null(gate.TryBeginPreparation(() => true));
        }
        using var current = await gate.EnterVpnMutationAsync();
        preparation.Dispose();
        Assert.True(current.IsHeld);
        Assert.Null(gate.TryBeginPreparation(() => true));
    }
}
