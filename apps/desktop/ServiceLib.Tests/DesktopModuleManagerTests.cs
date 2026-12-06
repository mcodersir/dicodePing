using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Manager;
using ServiceLib.Models.Configs;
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

    [Theory]
    [InlineData(ECoreType.Xray)]
    [InlineData(ECoreType.sing_box)]
    public void ColdGeneratedRouteCanSaveNextChoiceWithoutClaimingMeasurementReady(ECoreType core)
    {
        var manager = DesktopModuleManager.Instance;
        var planned = Standard with { Core = core };
        Assert.Equal(DesktopModuleCompatibility.NextConnection, manager.Resolve(DesktopConnectionModule.RouteCheck, planned));
        Assert.Equal(DesktopModuleCompatibility.Supported, manager.Resolve(DesktopConnectionModule.RouteCheck,
            planned with { RouteMeasurementReady = true }));

        var proposed = manager.ApplyChoice(default, DesktopConnectionModule.RouteCheck, true);
        Assert.True(manager.ValidatePreferences(default, proposed, planned));
        Assert.Equal(DesktopModuleCompatibility.PermissionRequired, manager.Resolve(DesktopConnectionModule.RouteCheck,
            planned with { Tun = true, TunPermission = false }));
        var imported = planned with { ProfileType = EConfigType.Custom };
        Assert.Equal(DesktopModuleCompatibility.ImportedJson, manager.Resolve(DesktopConnectionModule.RouteCheck, imported));
        Assert.False(manager.ValidatePreferences(default, proposed, imported));
        Assert.True(manager.ValidatePreferences(default, proposed, imported with { RouteMeasurementReady = true }));
        Assert.Equal(DesktopModuleCompatibility.ImportedJson, manager.Resolve(DesktopConnectionModule.Tracking,
            imported with { RouteMeasurementReady = true }));
    }

    [Fact]
    public void RouteReadinessRequiresExactLeaseCoreModeAndStartupSelection()
    {
        var live = new Config { IndexId = "route-a", TunModeItem = new() };
        var lifetime = new DesktopAutomaticCheckLifetime<object>();
        var owner = new object();
        var observed = DesktopModuleRouteObservation.Capture(live);
        var startup = new DesktopAutomaticCheckLifetime<object>.Route(live.ReadActiveSelection(), ECoreType.Xray, false);
        var first = lifetime.Publish(1, owner, null, null, startup);
        Assert.True(lifetime.Confirms(first, live, observed, ECoreType.Xray));
        Assert.False(lifetime.Confirms(first, live, observed, ECoreType.sing_box));
        Assert.False(lifetime.Confirms(first, new Config { IndexId = "route-a" }, observed, ECoreType.Xray));

        live.TunModeItem.EnableTun = true;
        Assert.False(lifetime.Confirms(first, live, DesktopModuleRouteObservation.Capture(live), ECoreType.Xray));
        live.TunModeItem.EnableTun = false;
        live.IndexId = "route-b";
        live.IndexId = "route-a";
        var sameId = DesktopModuleRouteObservation.Capture(live);
        Assert.False(lifetime.Confirms(first, live, sameId, ECoreType.Xray));
        var pending = lifetime.Publish(2, new object(), null, null);
        Assert.False(lifetime.Confirms(pending, live, sameId, ECoreType.Xray));

        var next = lifetime.Publish(3, new object(), null, null,
            new(live.ReadActiveSelection(), ECoreType.Xray, false));
        Assert.False(lifetime.Confirms(first, live, sameId, ECoreType.Xray));
        Assert.True(lifetime.Confirms(next, live, sameId, ECoreType.Xray));
        lifetime.Retire();
        Assert.False(lifetime.Confirms(next, live, sameId, ECoreType.Xray));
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
    public async Task ClearingRouteChecksDropsOnlyRouteHistoryAndSuppressesInFlightResults()
    {
        var clock = new TestClock();
        var manager = New(clock);
        var token = TestContext.Current.CancellationToken;
        await manager.RunAutomaticCheckAsync(1, true, _ => Task.FromResult(45), value => value, -1, token);
        manager.Materialize(DesktopConnectionModule.Advertising, true, () => "rule", new List<string>());
        clock.Advance(TimeSpan.FromSeconds(31));
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inFlight = manager.RunAutomaticCheckAsync(2, true, ct => pending.Task.WaitAsync(ct), value => value, -1, token);

        manager.ClearRecentRouteChecks();
        Assert.Empty(manager.ReadRecentRouteChecks());
        Assert.Equal(DesktopConnectionModule.Advertising, Assert.Single(manager.ReadHealth()).Module);
        pending.SetResult(55);
        Assert.Equal(55, await inFlight);
        Assert.Empty(manager.ReadRecentRouteChecks());
        Assert.Empty(manager.ReadHealth(2));
        Assert.Equal(-1, await manager.RunAutomaticCheckAsync(3, true, _ => Task.FromResult(65), value => value, -1, token));

        clock.Advance(TimeSpan.FromSeconds(31));
        await manager.RunAutomaticCheckAsync(3, true, _ => Task.FromResult(65), value => value, -1, token);
        Assert.Equal(65, Assert.Single(manager.ReadRecentRouteChecks()).ResponseTimeMs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidHistoryCapabilityCannotReadOrClearButLeavesTheCheckIntact(bool invalidActivation)
    {
        var clock = new TestClock();
        var catalog = System.Text.Json.Nodes.JsonNode.Parse(ModuleCatalogData514.Json)!;
        var history = catalog["modules"]!.AsArray().Single(module =>
            module?["id"]?.GetValue<string>() == "connection_quality_history")!;
        if (invalidActivation) history["activation"] = "automatic";
        else history["support"]![0]!["capabilities"] =
            new System.Text.Json.Nodes.JsonArray(System.Text.Json.Nodes.JsonValue.Create("explicit_module_action"));
        var manager = new DesktopModuleManager(catalog.ToJsonString(), clock);
        Assert.False(manager.CanReadRouteHistory);
        Assert.Equal(44, await manager.RunAutomaticCheckAsync(1, true, _ => Task.FromResult(44), r => r, -1,
            TestContext.Current.CancellationToken));
        manager.ClearRecentRouteChecks();
        Assert.Equal(44, Assert.Single(manager.ReadHealth(1)).ObservedRttMs);
        Assert.Empty(manager.ReadRecentRouteChecks());
    }

    [Fact]
    public void ConnectionHistoryCapabilityIsDesktopLocalAndIsNotAPreference()
    {
        var manager = New(new TestClock());
        Assert.True(manager.CanReadRouteHistory);
        Assert.Equal(DesktopModuleCompatibility.UnknownContext,
            manager.Resolve(DesktopConnectionModule.ConnectionQualityHistory, new(null, null, false, false, Platform: "android")));
        Assert.Throws<ArgumentOutOfRangeException>(() => manager.ApplyChoice(default,
            DesktopConnectionModule.ConnectionQualityHistory, true));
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

    [Theory]
    [InlineData("stop")]
    [InlineData("primary")]
    [InlineData("bridge")]
    [InlineData("fox")]
    [InlineData("replacement")]
    public async Task RetiringReadyOwnerCancelsRunningOptionalCheckWithoutStaleHistory(string reason)
    {
        var clock = new TestClock();
        var manager = New(clock);
        var lifetime = new DesktopAutomaticCheckLifetime<object>();
        var primary = new object();
        var bridge = new object();
        var fox = new object();
        var old = lifetime.Publish(1, primary, bridge, fox);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = manager.RunAutomaticCheckAsync(old.Session, true, async token =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return 77;
        }, value => value, -1, old.Token, currentConsent: () => lifetime.IsCurrent(old));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        var newer = new object();
        switch (reason)
        {
            case "stop": lifetime.Retire(); break;
            case "primary": lifetime.RetireOwner(primary); break;
            case "bridge": lifetime.RetireOwner(bridge); break;
            case "fox": lifetime.RetireOwner(fox); break;
            case "replacement": lifetime.Publish(2, newer, null, null); break;
            default: throw new InvalidOperationException();
        }

        Assert.False(lifetime.IsCurrent(old));
        Assert.True(old.Token.IsCancellationRequested);
        Assert.Equal(-1, await active.WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        Assert.Empty(manager.ReadHealth());
        Assert.Empty(manager.ReadRecentRouteChecks());

        var next = lifetime.Read() ?? lifetime.Publish(2, newer, null, null);
        lifetime.RetireOwner(primary);
        lifetime.RetireOwner(bridge);
        lifetime.RetireOwner(fox);
        lifetime.Retire(old);
        Assert.True(lifetime.IsCurrent(next));
        Assert.False(next.Token.IsCancellationRequested);
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(21, await manager.RunAutomaticCheckAsync(next.Session, true, _ => Task.FromResult(21),
            value => value, -1, next.Token, currentConsent: () => lifetime.IsCurrent(next)));
    }

    [Fact]
    public void RetiredLeaseCannotIssueLiveTokenToALateReader()
    {
        var lifetime = new DesktopAutomaticCheckLifetime<object>();
        var lease = lifetime.Publish(1, new object(), null, null);
        lifetime.RetireOwner(new object());
        Assert.True(lifetime.IsCurrent(lease));
        lifetime.Retire();
        Assert.Null(lifetime.Read());
        Assert.True(lease.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task RetirementClosesAnInFlightOwnedLoopbackHttpTransaction()
    {
        var testToken = TestContext.Current.CancellationToken;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var address = (System.Net.IPEndPoint)listener.LocalEndpoint;
        var proxy = new System.Net.WebProxy($"http://127.0.0.1:{address.Port}");
        var lifetime = new DesktopAutomaticCheckLifetime<object>();
        var lease = lifetime.Publish(1, new object(), null, null);
        var manager = New();
        var result = manager.RunAutomaticCheckAsync(lease.Session, true,
            token => ProxyHealthProbe.MeasureAsync("http://owned.invalid/generate_204", proxy,
                TimeSpan.FromSeconds(15), token, 1),
            value => value, -1, lease.Token, currentConsent: () => lifetime.IsCurrent(lease));
        using var accepted = await listener.AcceptTcpClientAsync(limit.Token);
        using var stream = accepted.GetStream();
        using var reader = new StreamReader(stream);
        Assert.Equal("GET http://owned.invalid/generate_204 HTTP/1.1", await reader.ReadLineAsync(limit.Token));
        string? line;
        do { line = await reader.ReadLineAsync(limit.Token); } while (!string.IsNullOrEmpty(line));
        Assert.NotNull(line);

        // Owned endpoint deliberately never replies or forwards the request.
        lifetime.Retire();
        Assert.Equal(-1, await result.WaitAsync(TimeSpan.FromSeconds(2), limit.Token));
        Assert.Null(await reader.ReadLineAsync(limit.Token));
        Assert.Empty(manager.ReadRecentRouteChecks());
    }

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
