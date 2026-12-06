using ServiceLib.Manager;
using Xunit;

namespace ServiceLib.Tests.Manager;

public class DesktopRecoveryProxyOwnershipTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ObsoleteOperationNeverCallsTheMutation(bool intentCurrent, bool ownsPrimary)
    {
        var fence = new DesktopRecoveryStartFence(() => true, () => intentCurrent);
        var calls = 0;
        var accepted = await fence.TryApplyProxyAsync(() => ownsPrimary, _ =>
        {
            calls++;
            return Task.FromResult(true);
        });
        Assert.False(accepted);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RechecksWhenTheMutationBoundaryIsReached(bool replacePrimary)
    {
        var intentCurrent = true;
        var ownsPrimary = true;
        var writes = 0;
        var fence = new DesktopRecoveryStartFence(() => true, () => intentCurrent);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = TestContext.Current.CancellationToken;
        var result = fence.TryApplyProxyAsync(() => ownsPrimary, async current =>
        {
            started.SetResult();
            await proceed.Task.WaitAsync(token);
            if (!current()) return false;
            writes++;
            return true;
        });
        await started.Task.WaitAsync(token);
        if (replacePrimary) ownsPrimary = false;
        else intentCurrent = false;
        proceed.SetResult();
        Assert.False(await result.WaitAsync(token));
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task RefusedMutationDoesNotCountAsCompletedWhileTheOwnerIsStillCurrent()
    {
        var fence = new DesktopRecoveryStartFence(() => true, () => true);
        Assert.False(await fence.TryApplyProxyAsync(() => true, current =>
        {
            Assert.True(current());
            return Task.FromResult(false);
        }));
    }

    [Fact]
    public async Task CurrentOperationAppliesOnceAndDoesNotUndoAnAlreadyStartedEffect()
    {
        var ownsPrimary = true;
        var fence = new DesktopRecoveryStartFence(() => true, () => true);
        var writes = 0;
        Assert.True(await fence.TryApplyProxyAsync(() => ownsPrimary, current =>
        {
            Assert.True(current());
            writes++;
            return Task.FromResult(true);
        }));
        Assert.False(await fence.TryApplyProxyAsync(() => ownsPrimary, current =>
        {
            Assert.True(current());
            writes++;
            ownsPrimary = false;
            return Task.FromResult(true);
        }));
        Assert.Equal(2, writes);
    }
}
