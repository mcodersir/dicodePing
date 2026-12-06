using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModuleManagerTests
{
    private static readonly DesktopModuleCapability Standard =
        new(EConfigType.VLESS, ECoreType.Xray, false, false, Platform: "windows");

    [Fact]
    public void RuntimeUsesCanonicalModuleIdsAndDoesNotAssumeUnsupportedCompatibility()
    {
        var manager = DesktopModuleManager.Instance;
        Assert.Equal("ad_block", manager.Describe(DesktopConnectionModule.Advertising)!.Id);
        Assert.Equal("anti_tracking", manager.Describe(DesktopConnectionModule.Tracking)!.Id);
        Assert.Equal("connection_route_check", manager.Describe(DesktopConnectionModule.RouteCheck)!.Id);
        Assert.Equal("udp_443_block", manager.Describe(DesktopConnectionModule.Udp443)!.Id);
        Assert.Equal("location_fixture", manager.Describe(DesktopConnectionModule.LocationLab)!.Id);
        Assert.False(manager.Describe(DesktopConnectionModule.RouteCheck)!.DefaultEnabled);
        Assert.Equal(DesktopModuleCompatibility.Supported, manager.Resolve(DesktopConnectionModule.Advertising, Standard));
        Assert.Equal(DesktopModuleCompatibility.PermissionRequired, manager.Resolve(DesktopConnectionModule.Advertising,
            Standard with { Tun = true, TunPermission = false }));
        Assert.Equal(DesktopModuleCompatibility.AlreadyEnforced, manager.Resolve(DesktopConnectionModule.Udp443,
            Standard with { Tun = true, TunPermission = true }));
        Assert.Equal(DesktopModuleCompatibility.UnknownContext, manager.Resolve(DesktopConnectionModule.Advertising,
            Standard with { Platform = "not-a-supported-os" }));
        Assert.Equal(DesktopModuleCompatibility.ComplexRoute, manager.Resolve(DesktopConnectionModule.Tracking,
            Standard with { ManagedElsewhere = true }));
        Assert.Equal(DesktopModuleCompatibility.ImportedJson, manager.Resolve(DesktopConnectionModule.Tracking,
            Standard with { ProfileType = EConfigType.Custom, RouteMeasurementReady = true }));
        Assert.Equal(DesktopModuleCompatibility.Supported, manager.Resolve(DesktopConnectionModule.RouteCheck,
            Standard with { ProfileType = EConfigType.Custom, RouteMeasurementReady = true }));
    }

    [Fact]
    public void UnsupportedEnablingIsBlockedAndDisablingRemainsPossible()
    {
        var manager = New();
        DesktopSmartEnginePreferences baseline = default;
        var proposed = manager.ApplyChoice(baseline, DesktopConnectionModule.Advertising, true);
        Assert.True(manager.ValidatePreferences(baseline, proposed, Standard));
        Assert.False(manager.ValidatePreferences(baseline, proposed, Standard with { UsesFullTemplate = true }));
        Assert.True(manager.ValidatePreferences(proposed, baseline, Standard with { UsesFullTemplate = true }));
        var corrupt = new DesktopModuleManager("{}", TimeProvider.System);
        Assert.Null(corrupt.Describe(DesktopConnectionModule.Advertising));
        Assert.False(corrupt.ValidatePreferences(baseline, proposed, Standard));
    }

    [Fact]
    public void RuntimeIsLazyFailureIsolatedAndHistoryIsBounded()
    {
        var manager = New();
        var list = new List<string>();
        var callbacks = 0;
        manager.Materialize(DesktopConnectionModule.Advertising, false, () => { callbacks++; return "undesired"; }, list);
        Assert.Equal(0, callbacks);
        Assert.Empty(manager.ReadHealth());
        manager.Materialize<string>(DesktopConnectionModule.Advertising, true, () => throw new IOException("private"), list);
        Assert.Empty(list);
        Assert.Equal(DesktopModuleHealth.Failed, Assert.Single(manager.ReadHealth()).Status);
        for (var i = 0; i < 120; i++)
            manager.Materialize(DesktopConnectionModule.Tracking, true, () => "test-only", list);
        Assert.Equal(120, list.Count);
        Assert.Equal(ModuleCatalogData514.DecisionHistoryMax, manager.ReadHealth().Count);
        Assert.All(manager.ReadHealth(), item => Assert.Equal(DesktopConnectionModule.Tracking, item.Module));
    }

    [Fact]
    public async Task AutomaticMeasurementIsConsentDrivenDeduplicatedAndRateLimited()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var callbacks = 0;
        Task<int> Measure(CancellationToken _) { callbacks++; return Task.FromResult(22); }
        Assert.Equal(-1, await manager.RunAutomaticCheckAsync(1, false, Measure, r => r, -1, TestContext.Current.CancellationToken));
        Assert.Empty(manager.ReadHealth());
        Assert.Equal(22, await manager.RunAutomaticCheckAsync(1, true, Measure, r => r, -1, TestContext.Current.CancellationToken));
        Assert.Equal(-1, await manager.RunAutomaticCheckAsync(1, true, Measure, r => r, -1, TestContext.Current.CancellationToken));
        Assert.Equal(-1, await manager.RunAutomaticCheckAsync(2, true, Measure, r => r, -1, TestContext.Current.CancellationToken));
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(22, await manager.RunAutomaticCheckAsync(2, true, Measure, r => r, -1, TestContext.Current.CancellationToken));
        Assert.Equal(2, callbacks);
        Assert.All(manager.ReadHealth(), row => Assert.Equal(22, row.ObservedRttMs));
    }

    [Fact]
    public async Task CancellationAndFaultDoNotLeakOrPoisonLaterSessions()
    {
        var clock = new TestClock();
        var manager = New(clock);
        using var cancel = new CancellationTokenSource();
        var active = manager.RunAutomaticCheckAsync(1, true, async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return 77;
        }, value => value, -1, cancel.Token);
        cancel.Cancel();
        Assert.Equal(-1, await active);
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(-1, await manager.RunAutomaticCheckAsync<int>(2, true,
            _ => throw new InvalidOperationException("private URL"), value => value, -1, TestContext.Current.CancellationToken));
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(3, await manager.RunAutomaticCheckAsync(3, true,
            _ => Task.FromResult(3), value => value, -1, TestContext.Current.CancellationToken));
        Assert.Equal(new[] { DesktopModuleHealth.Cancelled, DesktopModuleHealth.Failed, DesktopModuleHealth.Completed },
            manager.ReadHealth().Select(row => row.Status));
    }

    [Fact]
    public async Task QueuedCheckDoesNotCallTransportAfterConsentWasRevoked()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var unblock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = TestContext.Current.CancellationToken;
        async Task<int> Occupy(CancellationToken cancel)
        {
            await unblock.Task.WaitAsync(cancel);
            return 15;
        }
        var a = manager.RunAutomaticCheckAsync(1, true, Occupy, r => r, -1, token);
        clock.Advance(TimeSpan.FromSeconds(31));
        var b = manager.RunAutomaticCheckAsync(2, true, Occupy, r => r, -1, token);
        clock.Advance(TimeSpan.FromSeconds(31));
        var consented = true;
        var started = false;
        var c = manager.RunAutomaticCheckAsync(3, true, _ =>
        {
            started = true;
            return Task.FromResult(20);
        }, r => r, -1, token, currentConsent: () => consented);
        Assert.False(c.IsCompleted);
        consented = false;
        unblock.TrySetResult();
        Assert.Equal(15, await a);
        Assert.Equal(15, await b);
        Assert.Equal(-1, await c);
        Assert.False(started);
        Assert.Empty(manager.ReadHealth(3));
    }

    [Fact]
    public async Task CompletedResultFromOldSessionIsNotVisibleInCurrentHealth()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(6, await manager.RunAutomaticCheckAsync(1, true, _ => Task.FromResult(6), r => r, -1, token));
        clock.Advance(TimeSpan.FromSeconds(31));
        var current = 2L;
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = manager.RunAutomaticCheckAsync(2, true, cancel => pending.Task.WaitAsync(cancel),
            r => r, -1, token, currentConsent: () => current == 2);
        current = 3;
        pending.SetResult(90);
        Assert.Equal(-1, await late);
        Assert.Equal(6, Assert.Single(manager.ReadHealth(1)).ObservedRttMs);
        Assert.Empty(manager.ReadHealth(2));
        Assert.Empty(manager.ReadHealth(3));
    }

    [Fact]
    public async Task RecentRouteChecksAreBoundedNewestFirstAndUseReturnedResponseTimeOnly()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var token = TestContext.Current.CancellationToken;
        Assert.Empty(manager.ReadRecentRouteChecks());
        for (var session = 1; session <= 8; session++)
        {
            var response = session;
            await manager.RunAutomaticCheckAsync(session, true, _ =>
            {
                clock.Advance(TimeSpan.FromMilliseconds(900));
                return Task.FromResult(response);
            }, r => r, -1, token);
            clock.Advance(TimeSpan.FromSeconds(31));
        }
        Assert.Equal(900, manager.ReadHealth(8).Single().Elapsed.TotalMilliseconds);
        var rows = manager.ReadRecentRouteChecks();
        Assert.Equal(new int?[] { 8, 7, 6, 5, 4, 3 }, rows.Select(row => row.ResponseTimeMs));
        Assert.All(rows, row => Assert.Equal(DesktopRouteCheckOutcome.Responded, row.Outcome));
        // Noise in internal module decisions cannot evict this purpose-specific, passive history.
        for (var i = 0; i < 110; i++)
            manager.Materialize(DesktopConnectionModule.Advertising, true, () => "private route", new List<string>());
        Assert.Equal(rows, manager.ReadRecentRouteChecks());
        Assert.Equal(new[] { "Outcome", "ResponseTimeMs" }, typeof(DesktopRouteCheckResult).GetProperties().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task RecentRouteChecksExcludeDeclinedSkippedCancelledAndSupersededWork()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var token = TestContext.Current.CancellationToken;
        await manager.RunAutomaticCheckAsync(1, false, _ => Task.FromResult(101), r => r, -1, token);
        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var superseded = manager.RunAutomaticCheckAsync(1, true, ct => late.Task.WaitAsync(ct), r => r, -1, token);
        await manager.RunAutomaticCheckAsync(2, true, _ => Task.FromResult(102), r => r, -1, token); // throttled
        clock.Advance(TimeSpan.FromSeconds(31));
        await manager.RunAutomaticCheckAsync(3, true, _ => Task.FromResult(0), r => r, -1, token);
        late.TrySetResult(103); // completed after a new session was accepted
        await superseded;
        clock.Advance(TimeSpan.FromSeconds(31));
        await manager.RunAutomaticCheckAsync(4, true, _ => Task.FromResult(int.MinValue), r => r, -1, token,
            includeResultInHistory: r => r != int.MinValue);
        clock.Advance(TimeSpan.FromSeconds(31));
        using var cancel = new CancellationTokenSource();
        var cancelled = manager.RunAutomaticCheckAsync(5, true, async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 104;
        }, r => r, -1, cancel.Token);
        cancel.Cancel();
        await cancelled;
        clock.Advance(TimeSpan.FromSeconds(31));
        await manager.RunAutomaticCheckAsync<int>(6, true, _ => throw new IOException("private https://192.0.2.3/"),
            r => r, -1, token);

        Assert.Equal(new[]
        {
            new DesktopRouteCheckResult(DesktopRouteCheckOutcome.Failed, null),
            new DesktopRouteCheckResult(DesktopRouteCheckOutcome.NoResult, null),
        }, manager.ReadRecentRouteChecks());
    }

    [Theory]
    [InlineData("https://example.test/generate_204", true)]
    [InlineData("https://example.test/path?secret=token", false)]
    [InlineData("https://example.test/path#private", false)]
    [InlineData("https://alice:secret@example.test/path", false)]
    [InlineData("file:///private", false)]
    public void AutomaticEndpointNeverCarriesUrlCredentialsOrQuery(string url, bool accepted) =>
        Assert.Equal(accepted, ConnectionHandler.IsSafeAutomaticTestUrl(url));

    private static DesktopModuleManager New(TimeProvider? clock = null) =>
        new(ModuleCatalogData514.Json, clock ?? TimeProvider.System);

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        internal void Advance(TimeSpan by) => _timestamp += by.Ticks;
    }
}
