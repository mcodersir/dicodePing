using System.Reflection;
using Xunit;

namespace ServiceLib.Tests.Manager;

public class DesktopRecoveryStartFenceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OriginalReceiptAndIntentAreCheckedAfterAcquiringTheRealLifecycleGate(bool changeReceipt)
    {
        var token = TestContext.Current.CancellationToken;
        var core = new CoreManager();
        var gate = (SemaphoreSlim)typeof(CoreManager)
            .GetField("_lifecycleGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(core)!;
        bool receiptCurrent = true;
        bool selectionCurrent = true;
        var fence = new DesktopRecoveryStartFence(() => receiptCurrent, () => selectionCurrent);
        await gate.WaitAsync(token);
        Task<bool> queued;
        try
        {
            queued = core.LoadCoreFencedAsync(null, null, fence);
            Assert.False(queued.IsCompleted);
            if (changeReceipt) receiptCurrent = false;
            else selectionCurrent = false;
        }
        finally { gate.Release(); }

        Assert.False(await queued.WaitAsync(token));
        Assert.Equal(1, gate.CurrentCount);
        // The stale request must not execute even null-context validation.
        Assert.Null(core.LastStartupError);
        // No real process, privileges, files or proxy are used by null context.
        // The gate is still reusable, and an invalid context is now a failed
        // start rather than a falsely reported successful load.
        Assert.False(await core.LoadCoreFencedAsync(null, null, null).WaitAsync(token));
        Assert.False(string.IsNullOrWhiteSpace(core.LastStartupError));
        Assert.Equal(1, gate.CurrentCount);
    }

    [Fact]
    public async Task RechecksAfterWaitingForWindowsEnrollmentMutationLease()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows owner gate only");
        var token = TestContext.Current.CancellationToken;
        var core = new CoreManager();
        var gate = (FoxOwnedWindowsPreVpnGate)typeof(CoreManager)
            .GetField("_foxEnrollmentGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(core)!;
        bool current = true;
        var fence = new DesktopRecoveryStartFence(() => true, () => current);
        Task<bool> queued;
        using (await gate.EnterVpnMutationAsync(token))
        {
            queued = core.LoadCoreFencedAsync(null, null, fence);
            Assert.False(queued.IsCompleted);
            current = false;
        }
        Assert.False(await queued.WaitAsync(token));
    }

    [Fact]
    public void OnceReplacementRetiresTheOldOwnerOnlySelectionAndIntentRemainCurrent()
    {
        bool oldOwnerCurrent = true;
        bool intentCurrent = true;
        var fence = new DesktopRecoveryStartFence(() => oldOwnerCurrent, () => intentCurrent);
        fence.CheckBeforeRetiringPrimary();
        oldOwnerCurrent = false;
        Assert.Throws<DesktopRecoveryStartFence.Obsolete>(fence.CheckBeforeRetiringPrimary);
        fence.CheckAfterRetiringPrimary();
        intentCurrent = false;
        Assert.Throws<DesktopRecoveryStartFence.Obsolete>(fence.CheckAfterRetiringPrimary);
        Assert.False(fence.IsCurrent());
    }
}
