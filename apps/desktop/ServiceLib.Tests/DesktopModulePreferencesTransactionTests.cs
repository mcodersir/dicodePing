using System.Text;
using System.Text.Json;
using ServiceLib.Handler;
using ServiceLib.Models.Configs;
using ServiceLib.Services;
using ServiceLib.Enums;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModulePreferencesTransactionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dicode-module-transaction-");
    private string SettingsPath => Path.Combine(_root.FullName, "settings.json");

    private static Config LegacyConfig(string gui = "{}") =>
        JsonSerializer.Deserialize<Config>("{\"GuiItem\":" + gui + "}")!;

    private static string Encode(Config config) => JsonSerializer.Serialize(config);

    [Fact]
    public async Task UndoOnlyOwnExactCommitAndDoesNotRewindNewerChanges()
    {
        var config = LegacyConfig();
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        var baseline = config.GuiItem.ReadModulePreferences();
        var applied = await service.WriteVersionAsync(SettingsPath, config, baseline, baseline.Values with { Advertising = true },
            Encode, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(applied);
        Assert.Same(applied, config.GuiItem.ReadModulePreferences());
        var undone = await service.WriteVersionAsync(SettingsPath, config, applied, baseline.Values,
            Encode, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(undone);
        Assert.Equal(baseline.Values, undone.Values);
        var newer = await service.WriteVersionAsync(SettingsPath, config, undone, undone.Values with { Tracking = true },
            Encode, cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(newer);
        Assert.Null(await service.WriteVersionAsync(SettingsPath, config, applied, baseline.Values, Encode,
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Same(newer, config.GuiItem.ReadModulePreferences());
    }

    [Fact]
    public async Task ExceptionsUseSameRevisionAndAtomicFileAndCanBeCleared()
    {
        var config = LegacyConfig();
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        var token = TestContext.Current.CancellationToken;
        var initial = config.GuiItem.ReadModulePreferences();
        Assert.Equal(0, initial.ManagedFilterExceptions);
        Assert.Null(await service.WriteVersionAsync(SettingsPath, config, initial, initial.Values, Encode,
            cancellationToken: token, managedFilterExceptions: 1 << 14));
        Assert.False(File.Exists(SettingsPath));
        Assert.Null(await service.WriteVersionAsync(SettingsPath, config, initial, initial.Values, Encode,
            cancellationToken: token, confirmBeforeCommit: () => Task.FromResult(false), managedFilterExceptions: 1056));
        Assert.Same(initial, config.GuiItem.ReadModulePreferences());
        var saved = await service.WriteVersionAsync(SettingsPath, config, initial, initial.Values, Encode,
            cancellationToken: token, managedFilterExceptions: 1056);
        Assert.NotNull(saved);
        Assert.Equal(1056, saved.ManagedFilterExceptions);
        Assert.Equal(1056, JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(SettingsPath, token))!
            .GuiItem.ReadModulePreferences().ManagedFilterExceptions);
        Assert.Null(await service.WriteVersionAsync(SettingsPath, config, initial, initial.Values, Encode,
            cancellationToken: token, managedFilterExceptions: 0));

        var switches = await service.WriteVersionAsync(SettingsPath, config, saved, saved.Values with { Advertising = true }, Encode,
            cancellationToken: token);
        Assert.NotNull(switches);
        Assert.Equal(1056, switches.ManagedFilterExceptions);
        var cleared = await service.WriteVersionAsync(SettingsPath, config, switches, switches.Values, Encode,
            cancellationToken: token, managedFilterExceptions: 0);
        Assert.NotNull(cleared);
        Assert.Equal(0, cleared.ManagedFilterExceptions);
        Assert.True(cleared.Values.Advertising);
        Assert.Equal(0, LegacyConfig("""{"ManagedFilterExceptionMask":16384}""").GuiItem.ManagedFilterExceptionMask);
    }

    [Fact]
    public void ExceptionEditsRequireGeneratedQualifiedRoutes()
    {
        var manager = DesktopModuleManager.Instance;
        var managed = new DesktopModuleCapability(EConfigType.VLESS, ECoreType.Xray, false, false);
        Assert.True(manager.CanChangeManagedFilterExceptions(0, 1056, managed));
        Assert.True(manager.CanChangeManagedFilterExceptions(1056, 0, managed));
        Assert.False(manager.CanChangeManagedFilterExceptions(0, 16384, managed));
        Assert.False(manager.CanChangeManagedFilterExceptions(0, 1056, managed with { ManagedElsewhere = true }));
        Assert.False(manager.CanChangeManagedFilterExceptions(0, 1056, managed with { UsesFullTemplate = true }));
        Assert.False(manager.CanChangeManagedFilterExceptions(0, 1056, managed with { ProfileType = EConfigType.Custom }));
    }

    [Fact]
    public async Task LegacySettingsCommitOnTheSameKeysAndKeepOtherValues()
    {
        var config = LegacyConfig("""
            {"AutoRun":true,"EnableStatistics":true,"BlockManagedTrackingDomains":true,"AutoCheckConnectedRoute":false}
            """);
        var gui = config.GuiItem;
        var old = gui.ReadModulePreferences();
        Assert.Equal(new DesktopSmartEnginePreferences(false, true, false, false), old.Values);
        Assert.False(LegacyConfig().GuiItem.ReadModulePreferences().Values.RouteCheck);
        Assert.True(LegacyConfig("""{"AutoCheckConnectedRoute":true}""").GuiItem.ReadModulePreferences().Values.RouteCheck);
        var desired = old.Values with { Advertising = true, Tracking = false, Udp443 = true };
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        Assert.True(await service.WriteAsync(SettingsPath, config, old, desired, Encode, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Same(gui, config.GuiItem);
        Assert.Equal(new DesktopSmartEnginePreferences(false, true, false, false), old.Values);
        Assert.Equal(desired, gui.ReadModulePreferences().Values);
        var json = await File.ReadAllTextAsync(SettingsPath, TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(json);
        var section = document.RootElement.GetProperty("GuiItem");
        Assert.True(section.GetProperty("BlockManagedAdvertisingDomains").GetBoolean());
        Assert.False(section.GetProperty("BlockManagedTrackingDomains").GetBoolean());
        Assert.True(section.GetProperty("BlockManagedUdp443").GetBoolean());
        Assert.False(section.GetProperty("AutoCheckConnectedRoute").GetBoolean());
        Assert.True(section.GetProperty("AutoRun").GetBoolean());
        Assert.True(section.GetProperty("EnableStatistics").GetBoolean());
        Assert.Equal(desired, JsonSerializer.Deserialize<Config>(json)!.GuiItem.ReadModulePreferences().Values);
    }

    [Fact]
    public async Task CancellationFailureAndStaleSelectionDoNotPublishOrReplace()
    {
        var config = LegacyConfig();
        var original = Encode(config);
        await File.WriteAllTextAsync(SettingsPath, original, TestContext.Current.CancellationToken);
        var old = config.GuiItem.ReadModulePreferences();
        var desired = old.Values with { Advertising = true, Tracking = true, Udp443 = true };
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        bool selected = true;
        Assert.False(await service.WriteAsync(SettingsPath, config, old, desired, draft =>
        {
            selected = false; // The connection selection changed after serializing the draft.
            return Encode(draft);
        }, () => selected, TestContext.Current.CancellationToken));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.WriteAsync(SettingsPath, config, old, desired, draft =>
        {
            canceled.Cancel();
            return Encode(draft);
        }, cancellationToken: canceled.Token));
        await Assert.ThrowsAsync<EncoderFallbackException>(() =>
            service.WriteAsync(SettingsPath, config, old, desired, _ => "\ud800", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Same(old, config.GuiItem.ReadModulePreferences());
        Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_root.FullName, ".dicode-config-*"));
    }

    [Fact]
    public async Task UnrelatedSaveWaitsAndDoesNotPersistARejectedDraft()
    {
        var file = new AtomicConfigFile();
        var service = new DesktopModulePreferencesTransaction(file);
        var config = LegacyConfig();
        var old = config.GuiItem.ReadModulePreferences();
        var desired = old.Values with { Advertising = true };
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rejected = Task.Run(() => service.WriteAsync(SettingsPath, config, old, desired, _ =>
        {
            entered.SetResult();
            proceed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            throw new InvalidOperationException("Synthetic failure after taking the draft.");
        }, cancellationToken: TestContext.Current.CancellationToken), TestContext.Current.CancellationToken);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            config.GuiItem.AutoRun = true;
            var unrelated = file.WriteAsync(SettingsPath, () => Encode(config), TestContext.Current.CancellationToken);
            Assert.False(unrelated.IsCompleted);
            Assert.Same(old, config.GuiItem.ReadModulePreferences());
            proceed.SetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => rejected);
            Assert.True(await unrelated);
            var reloaded = JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(SettingsPath, TestContext.Current.CancellationToken))!;
            Assert.True(reloaded.GuiItem.AutoRun);
            Assert.False(reloaded.GuiItem.BlockManagedAdvertisingDomains);
        }
        finally { proceed.TrySetResult(); }
    }

    [Fact]
    public async Task ReusedBaselineIsRejectedEvenAfterChangingBack()
    {
        var config = LegacyConfig();
        var initial = config.GuiItem.ReadModulePreferences();
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        Assert.True(await service.WriteAsync(SettingsPath, config, initial, initial.Values with { Udp443 = true }, Encode, cancellationToken: TestContext.Current.CancellationToken));
        var after = config.GuiItem.ReadModulePreferences();
        Assert.True(await service.WriteAsync(SettingsPath, config, after, initial.Values, Encode, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(initial.Values, config.GuiItem.ReadModulePreferences().Values);
        Assert.NotSame(initial, config.GuiItem.ReadModulePreferences());
        Assert.False(await service.WriteAsync(SettingsPath, config, initial, initial.Values with { Tracking = true }, Encode, cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(config.GuiItem.BlockManagedTrackingDomains);
    }

    [Fact]
    public async Task ChangedRouteAfterStagingDoesNotReplaceOrPublish()
    {
        var cancel = TestContext.Current.CancellationToken;
        var config = LegacyConfig();
        var original = Encode(config);
        await File.WriteAllTextAsync(SettingsPath, original, cancel);
        var baseline = config.GuiItem.ReadModulePreferences();
        var service = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        var enteredFinalCheck = false;
        Assert.False(await service.WriteAsync(SettingsPath, config, baseline,
            baseline.Values with { Advertising = true, Tracking = true }, Encode, cancellationToken: cancel,
            confirmBeforeCommit: async () =>
            {
                enteredFinalCheck = true;
                Assert.Single(Directory.GetFiles(_root.FullName, ".dicode-config-*"));
                Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath, cancel));
                return false;
            }));
        Assert.True(enteredFinalCheck);
        Assert.Same(baseline, config.GuiItem.ReadModulePreferences());
        Assert.Equal(original, await File.ReadAllTextAsync(SettingsPath, cancel));
        Assert.Empty(Directory.GetFiles(_root.FullName, ".dicode-config-*"));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
