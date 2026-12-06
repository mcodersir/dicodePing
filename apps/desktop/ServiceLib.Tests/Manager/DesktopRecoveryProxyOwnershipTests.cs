using ServiceLib.Handler.SysProxy;
using ServiceLib.Manager;
using Xunit;

namespace ServiceLib.Tests.Manager;

[CollectionDefinition("WindowsWinInet", DisableParallelization = true)]
public sealed class WindowsWinInetCollection;

[Collection("WindowsWinInet")]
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

    [Fact]
    public void AbortedMidMutationRollsBackAppliedConnectionsInReverseOrder()
    {
        if (!OperatingSystem.IsWindows()) return;

        var ownsPrimary = true;
        var backend = new FakeWindowsProxyMutationBackend(
            [null, "DialUp-One", "DialUp-Two"],
            new Dictionary<string, ProxySettingWindows.WindowsProxyConnectionSnapshot>
            {
                [""] = new(null, 1, null, null, null),
                ["DialUp-One"] = new("DialUp-One", 9, "10.0.0.1:8080", "localhost", null),
                ["DialUp-Two"] = new("DialUp-Two", 1, null, null, "http://127.0.0.1/pac")
            },
            onApply: (conn, _) =>
            {
                if (conn == "DialUp-One") ownsPrimary = false;
                return true;
            });

        var applied = ProxySettingWindows.TrySetProxyWithRollback(
            "127.0.0.1:10808", "localhost;<local>", 2, () => ownsPrimary, out var snapshots, backend);

        Assert.False(applied);
        Assert.Empty(snapshots);
        Assert.Equal([null, "DialUp-One"], backend.AppliedConnections);
        Assert.DoesNotContain("DialUp-Two", backend.AppliedConnections);
        Assert.Equal(["DialUp-One", null], backend.RestoredConnections);
        Assert.Equal(new ProxySettingWindows.WindowsProxyConnectionSnapshot(null, 1, null, null, null), backend.State[""]);
        Assert.Equal(new ProxySettingWindows.WindowsProxyConnectionSnapshot("DialUp-One", 9, "10.0.0.1:8080", "localhost", null), backend.State["DialUp-One"]);
    }

    [Fact]
    public void ExceptionDuringLaterConnectionMutationRollsBackPreviousConnections()
    {
        if (!OperatingSystem.IsWindows()) return;

        var backend = new FakeWindowsProxyMutationBackend(
            [null, "DialUp-Failing"],
            new Dictionary<string, ProxySettingWindows.WindowsProxyConnectionSnapshot>
            {
                [""] = new(null, 1, "old-proxy:3128", "*.internal", null),
                ["DialUp-Failing"] = new("DialUp-Failing", 1, null, null, null)
            },
            onApply: (conn, _) =>
            {
                if (conn == "DialUp-Failing") throw new InvalidOperationException("Simulated WinINet failure");
                return true;
            });

        var applied = ProxySettingWindows.TrySetProxyWithRollback(
            "127.0.0.1:10808", "localhost", 2, () => true, out var snapshots, backend);

        Assert.False(applied);
        Assert.Empty(snapshots);
        Assert.Equal([null], backend.RestoredConnections);
        Assert.Equal("old-proxy:3128", backend.State[""].ProxyServer);
        Assert.Equal("*.internal", backend.State[""].ProxyBypass);
    }

    [Fact]
    public void WindowsOsNamedProxyRollbackRestoresLiveWinInetStateWhenOwnershipIsLost()
    {
        if (!OperatingSystem.IsWindows()) return;

        var baseline = ProxySettingWindows.CaptureConnectionSnapshot(null);
        var ownsPrimary = true;
        ProxySettingWindows.WindowsProxyConnectionSnapshot? mutatedSnapshot = null;
        try
        {
            var probeBackend = new LiveLanAbortAfterWriteBackend(
                () =>
                {
                    if (OperatingSystem.IsWindows())
                    {
                        mutatedSnapshot = ProxySettingWindows.CaptureConnectionSnapshot(null);
                    }
                    ownsPrimary = false;
                });

            var applied = ProxySettingWindows.TrySetProxyWithRollback(
                "127.0.0.1:59876", "localhost;<local>", 2, () => ownsPrimary, out var snapshots, probeBackend);

            Assert.False(applied);
            Assert.Empty(snapshots);
            Assert.NotNull(mutatedSnapshot);
            Assert.Equal("127.0.0.1:59876", mutatedSnapshot!.Value.ProxyServer);
            Assert.NotEqual(0, mutatedSnapshot.Value.Flags & (int)ProxySettingWindows.PerConnFlags.PROXY_TYPE_PROXY);

            var afterRollback = ProxySettingWindows.CaptureConnectionSnapshot(null);
            Assert.Equal(baseline.Flags, afterRollback.Flags);
            Assert.Equal(baseline.ProxyServer ?? string.Empty, afterRollback.ProxyServer ?? string.Empty);
            Assert.Equal(baseline.ProxyBypass ?? string.Empty, afterRollback.ProxyBypass ?? string.Empty);
            Assert.Equal(baseline.AutoConfigUrl ?? string.Empty, afterRollback.AutoConfigUrl ?? string.Empty);
        }
        finally
        {
            ProxySettingWindows.RestoreConnectionSnapshot(baseline);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class LiveLanAbortAfterWriteBackend(Action afterLanWrite) : ProxySettingWindows.IWindowsProxyMutationBackend
    {
        public IReadOnlyList<string?> GetTargetConnections() => [null];
        public ProxySettingWindows.WindowsProxyConnectionSnapshot Capture(string? connectionName) =>
            ProxySettingWindows.CaptureConnectionSnapshot(connectionName);
        public bool Apply(string? connectionName, string? strProxy, string? exceptions, int type)
        {
            var result = ProxySettingWindows.SetConnectionProxy(connectionName, strProxy, exceptions, type);
            afterLanWrite();
            return result;
        }
        public void Restore(ProxySettingWindows.WindowsProxyConnectionSnapshot snapshot) =>
            ProxySettingWindows.RestoreConnectionSnapshot(snapshot);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private sealed class FakeWindowsProxyMutationBackend(
        IReadOnlyList<string?> connections,
        Dictionary<string, ProxySettingWindows.WindowsProxyConnectionSnapshot> state,
        Func<string?, int, bool> onApply) : ProxySettingWindows.IWindowsProxyMutationBackend
    {
        public Dictionary<string, ProxySettingWindows.WindowsProxyConnectionSnapshot> State { get; } = new(state);
        public List<string?> AppliedConnections { get; } = [];
        public List<string?> RestoredConnections { get; } = [];

        public IReadOnlyList<string?> GetTargetConnections() => connections;

        public ProxySettingWindows.WindowsProxyConnectionSnapshot Capture(string? connectionName) =>
            State[connectionName ?? ""];

        public bool Apply(string? connectionName, string? strProxy, string? exceptions, int type)
        {
            if (!onApply(connectionName, type)) return false;
            AppliedConnections.Add(connectionName);
            State[connectionName ?? ""] = new(connectionName, 3, strProxy, exceptions, null);
            return true;
        }

        public void Restore(ProxySettingWindows.WindowsProxyConnectionSnapshot snapshot)
        {
            RestoredConnections.Add(snapshot.ConnectionName);
            State[snapshot.ConnectionName ?? ""] = snapshot;
        }
    }
}
