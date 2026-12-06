using ServiceLib.Tests.CoreConfig;
using Xunit;

namespace ServiceLib.Tests.Manager;

public class DesktopRecoveryStageTests
{
    [Fact]
    public async Task OriginalXrayBytesStageAgainstOwnedStoreWithoutWritesOrPortReservation()
    {
        const string id = "owned-recovery-profile";
        var token = TestContext.Current.CancellationToken;
        var previousData = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        var previousConfig = AppManager.Instance.Config;
        var dataDir = Path.Combine(Path.GetTempPath(), "dicode-stage-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("DICODE_DATA_DIR", dataDir);
        // Keep the emitted port unavailable. The staging code must not probe
        // or substitute a new port; this fixture listens only on loopback.
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        var effectivePort = ((IPEndPoint)occupied.LocalEndpoint).Port;
        var requestedPort = effectivePort == 10808 ? 10809 : 10808;
        var cfg = CoreConfigTestFactory.CreateConfig(ECoreType.Xray);
        cfg.IndexId = id;
        cfg.Inbound[0].LocalPort = requestedPort;
        CoreConfigTestFactory.BindAppManagerConfig(cfg);

        var route = new RoutingItem { Id = "owned-recovery-route", IsActive = true, RuleSet = "[]" };
        var original = CoreConfigTestFactory.CreateVmessNode(ECoreType.Xray, id, "owned-stage-fixture");
        original.Address = "127.0.0.1";
        original.Password = "913813f7-22f6-4b2f-8045-534e8cedd651";
        var store = new SQLiteHelper();
        try
        {
            store.CreateTable<ProfileItem>();
            store.CreateTable<RoutingItem>();
            store.CreateTable<DNSItem>();
            store.CreateTable<FullConfigTemplateItem>();
            await store.InsertAsync(original);
            await store.InsertAsync(route);
            var activeFile = Path.Combine(dataDir, "active-core-sentinel.json");
            await File.WriteAllTextAsync(activeFile, "owned fixture; do not modify", token);

            var launchSettings = JsonUtils.DeepCopy(cfg);
            launchSettings.Inbound[0].LocalPort = effectivePort;
            var expectedBuild = await CoreConfigContextBuilder.BuildRecoveryCandidate(launchSettings, original, route, null, null);
            Assert.True(expectedBuild.Success);
            var expectedContext = expectedBuild.Context with
            { OriginalActiveSelection = cfg.ReadActiveSelection(), RequestedLocalPort = requestedPort };
            var expected = await CoreConfigHandler.GenerateClientConfig(expectedContext, fileName: null);
            Assert.True(expected.Success);
            var proof = DesktopPreparedPrimaryConfig.Capture(expectedContext, ECoreType.Xray, Assert.IsType<string>(expected.Data), cfg);
            Assert.NotNull(proof);

            var gate = new DesktopCoreExitEvidence<ProcessService>();
            using var owner = new ProcessService("owned-unstarted-fixture", "", dataDir, false, false, null, null);
            using var reload = new SemaphoreSlim(1);
            gate.BeginPrimary(owner);
            Assert.True(gate.MarkReady(owner, 1, chainRunning: true, proof));
            var observation = gate.ObservePrimaryExit(owner, 1);
            var receipt = observation.ReadyPrimary!;
            var signal = DesktopRecoveryExit.FromPrimary(-9, observation);
            Assert.Equal(DesktopRecoveryIntakeDisposition.Stage, DesktopRecoveryIntake.Classify(signal));
            Assert.True(gate.IsCurrentReadyExit(receipt));
            Assert.False(gate.IsCurrentReadyExit(receipt with { }));

            var filesBefore = Directory.GetFiles(dataDir, "*", SearchOption.AllDirectories)
                .ToDictionary(file => file, File.ReadAllBytes);
            var result = await Stage();
            Assert.Equal(DesktopRecoveryStageKind.Prepared, result.Kind);
            Assert.Equal(effectivePort, result.Candidate!.AppConfig.Inbound[0].LocalPort);
            Assert.Equal(requestedPort, cfg.Inbound[0].LocalPort);
            Assert.Equal(route.Id, result.Candidate.RoutingItem!.Id);
            Assert.Same(receipt.PreparedConfig, proof);
            // A match is allowed to return to the existing reload boundary.
            // There is no launcher or OS callback inside this production gate.
            Assert.True(await EnterExistingReload());
            Assert.Equal(0, reload.CurrentCount);
            reload.Release();
            Assert.Equal(filesBefore.Keys.Order(), Directory.GetFiles(dataDir, "*", SearchOption.AllDirectories).Order());
            foreach (var (file, before) in filesBefore)
                Assert.Equal(before, await File.ReadAllBytesAsync(file, token));

            original.Address = "127.0.0.2";
            await store.ReplaceAsync(original);
            Assert.Equal(DesktopRecoveryStageKind.ConfigurationChanged, (await Stage()).Kind);
            Assert.False(await EnterExistingReload());
            Assert.Equal(1, reload.CurrentCount);
            await store.DeleteAsync(original);
            Assert.Equal(DesktopRecoveryStageKind.MissingProfile, (await Stage()).Kind);
            Assert.False(await EnterExistingReload());
            Assert.Equal(1, reload.CurrentCount);

            original.Address = "127.0.0.1";
            await store.InsertAsync(original);
            route.IsActive = false;
            await store.UpdateAsync(route);
            Assert.Equal(DesktopRecoveryStageKind.NoUniqueActiveRouting, (await Stage()).Kind);
            Assert.False((await store.TableAsync<RoutingItem>().FirstOrDefaultAsync())!.IsActive);

            var replacementRoute = new RoutingItem { Id = "another-owned-route", IsActive = true, RuleSet = "[]" };
            await store.InsertAsync(replacementRoute);
            Assert.Equal(DesktopRecoveryStageKind.ConfigurationChanged, (await Stage()).Kind);
            route.IsActive = true;
            await store.UpdateAsync(route);
            Assert.Equal(DesktopRecoveryStageKind.NoUniqueActiveRouting, (await Stage()).Kind);

            // The real intake waits for the reload gate before reading anything.
            // A selection change while queued must keep the legacy body unreachable.
            await reload.WaitAsync(token);
            var queued = EnterExistingReload();
            Assert.False(queued.IsCompleted);
            cfg.IndexId = "another-profile";
            reload.Release();
            Assert.False(await queued);
            Assert.Equal(1, reload.CurrentCount);
            cfg.IndexId = id;
            Assert.False(await EnterExistingReload());
            Assert.Equal(DesktopRecoveryStageKind.Stale, (await Stage()).Kind);
            gate.RetirePrimary();
            Assert.False(gate.IsCurrentReadyExit(receipt));
            Assert.False(await EnterExistingReload());
            Assert.Equal("owned fixture; do not modify", await File.ReadAllTextAsync(activeFile, token));

            Task<DesktopRecoveryStageResult> Stage() => DesktopRecoveryStage.PrepareAsync(
                receipt.PreparedConfig, () => AppManager.Instance.Config, () => gate.IsCurrentReadyExit(receipt), () => store, token);
            Task<bool> EnterExistingReload() => DesktopRecoveryIntake.TryEnterExistingReloadAsync(
                reload, signal, () => gate.IsCurrentReadyExit(receipt), _ => Stage());
        }
        finally
        {
            await store.DisposeDbConnectionAsync();
            CoreConfigTestFactory.BindAppManagerConfig(previousConfig);
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", previousData);
            Directory.Delete(dataDir, recursive: true);
        }
    }

    [Fact]
    public void BridgeEntryHopAndUnprovenPrimaryKeepSeparateLegacyDisposition()
    {
        Assert.Equal(DesktopRecoveryIntakeDisposition.Legacy,
            DesktopRecoveryIntake.Classify(DesktopRecoveryExit.FromBridge(-1)));
        Assert.Equal(DesktopRecoveryIntakeDisposition.Legacy,
            DesktopRecoveryIntake.Classify(DesktopRecoveryExit.FromEntryHop()));
        Assert.Equal(DesktopRecoveryIntakeDisposition.Legacy, DesktopRecoveryIntake.Classify(
            DesktopRecoveryExit.FromPrimary(-1, new(DesktopCoreExitKind.StartingPrimary))));
        Assert.Equal(DesktopRecoveryIntakeDisposition.Ignore, DesktopRecoveryIntake.Classify(
            DesktopRecoveryExit.FromPrimary(-1, new(DesktopCoreExitKind.StalePrimary))));
        Assert.Equal(DesktopRecoveryIntakeDisposition.Ignore, DesktopRecoveryIntake.Classify(
            DesktopRecoveryExit.FromPrimary(-1, new(DesktopCoreExitKind.DuplicatePrimary))));
    }

    [Fact]
    public async Task QuietStageLogScopeRestoresNestedStateWithoutMutingUnrelatedFlow()
    {
        Assert.False(Logging.IsQuietPreparation);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outside = Task.Run(async () =>
        {
            await release.Task;
            return Logging.IsQuietPreparation;
        });
        using (Logging.BeginQuietPreparation())
        {
            Assert.True(Logging.IsQuietPreparation);
            using (Logging.BeginQuietPreparation())
            {
                release.SetResult();
                Assert.False(await outside);
                Assert.True(Logging.IsQuietPreparation);
            }
            Assert.True(Logging.IsQuietPreparation);
        }
        Assert.False(Logging.IsQuietPreparation);
    }
}
