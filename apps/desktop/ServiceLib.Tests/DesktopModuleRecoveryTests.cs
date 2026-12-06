using System.Text.Json;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Models.Configs;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class DesktopModuleRecoveryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dicode-module-checkpoint-test-" + Guid.NewGuid().ToString("N"));
    private static readonly DesktopModuleCapability Supported = new(EConfigType.VLESS, ECoreType.Xray, false, false);
    private string SettingsPath => Path.Combine(_directory, "settings.json");
    private string CheckpointPath => Path.Combine(_directory, "local-only", "checkpoint.json");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public DesktopModuleRecoveryTests() => Directory.CreateDirectory(_directory);
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private DesktopModuleRecovery Store(DesktopModuleRecovery.CommitPreferences? commit = null)
    {
        var transaction = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        return new(() => CheckpointPath, new AtomicConfigFile(), commit ?? ((config, expected, proposed, route, still, token, confirm) =>
            transaction.WriteVersionAsync(SettingsPath, config, expected, proposed, value => JsonSerializer.Serialize(value),
                still, token, confirm)));
    }

    private static DesktopModulePreferenceVersion Revision(Config config) => config.GuiItem.ReadModulePreferences();
    private async Task<DesktopModuleRecoveryPreview> SaveThenChange(DesktopModuleRecovery store, Config config)
    {
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        Assert.Equal(DesktopModuleRecoveryStatus.Saved, await store.SaveAsync(config, Revision(config), Token));
        config.GuiItem.BlockManagedAdvertisingDomains = false;
        var checkedPreview = await store.PreviewAsync(config, Revision(config), Supported, Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Preview, checkedPreview.Status);
        return Assert.IsType<DesktopModuleRecoveryPreview>(checkedPreview.Preview);
    }

    [Fact]
    public async Task PersistsOnlyFourFlagsAndRestoresWithoutRequiringOldRevision()
    {
        var store = Store();
        var config = new Config { GuiItem = new(), IndexId = "sensitive-private-profile-id" };
        config.GuiItem.AutoRun = true;
        var preview = await SaveThenChange(store, config);
        var savedCheckpoint = await File.ReadAllTextAsync(CheckpointPath, Token);
        Assert.Equal("{\"schema\":1,\"modules\":{\"ad_block\":true,\"anti_tracking\":false,\"udp_443_block\":false,\"connection_route_check\":false}}", savedCheckpoint);
        Assert.DoesNotContain("sensitive-private-profile-id", savedCheckpoint);
        Assert.False(File.Exists(SettingsPath));       // Preview did not write the app config.
        Assert.False(config.GuiItem.BlockManagedAdvertisingDomains);
        Assert.True(preview.Checkpoint.Advertising);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CheckpointPath));

        var laterStore = Store();
        var laterPreview = await laterStore.PreviewAsync(config, Revision(config), Supported, Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Preview, laterPreview.Status);
        var restored = await laterStore.RestoreAsync(config, laterPreview.Preview!, () => true,
            () => Task.FromResult(Supported), Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Restored, restored.Status);
        Assert.Same(restored.RestoredVersion, Revision(config));
        var reloaded = JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(SettingsPath, Token))!;
        Assert.True(reloaded.GuiItem.BlockManagedAdvertisingDomains);
        Assert.True(reloaded.GuiItem.AutoRun);
        Assert.Equal("sensitive-private-profile-id", reloaded.IndexId);
        Assert.Equal(savedCheckpoint, await File.ReadAllTextAsync(CheckpointPath, Token));
    }

    [Fact]
    public async Task CheckpointNeverContainsOrRewindsManagedFilterExceptions()
    {
        var store = Store();
        var config = new Config { GuiItem = new() };
        config.GuiItem.ManagedFilterExceptionMask = 32;
        var stalePreview = await SaveThenChange(store, config);
        var checkpoint = await File.ReadAllTextAsync(CheckpointPath, Token);
        Assert.DoesNotContain("exception", checkpoint, StringComparison.OrdinalIgnoreCase);
        config.GuiItem.ManagedFilterExceptionMask = 1056;
        Assert.Equal(DesktopModuleRecoveryStatus.Stale,
            (await store.RestoreAsync(config, stalePreview, () => true, () => Task.FromResult(Supported), Token)).Status);
        var current = await store.PreviewAsync(config, Revision(config), Supported, Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Restored,
            (await store.RestoreAsync(config, current.Preview!, () => true, () => Task.FromResult(Supported), Token)).Status);
        Assert.True(config.GuiItem.BlockManagedAdvertisingDomains);
        Assert.Equal(1056, config.GuiItem.ManagedFilterExceptionMask);
        Assert.Equal(1056, JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(SettingsPath, Token))!
            .GuiItem.ManagedFilterExceptionMask);
    }

    [Fact]
    public async Task RouteOrPreferenceRevisionChangeBlocksRestoreBeforeAnyConfigWrite()
    {
        var calls = 0;
        var store = Store((_, _, _, _, _, _, _) =>
        {
            calls++;
            return Task.FromResult<DesktopModulePreferenceVersion?>(null);
        });
        var config = new Config { GuiItem = new() };
        var plan = await SaveThenChange(store, config);
        Assert.Equal(DesktopModuleRecoveryStatus.Stale,
            (await store.RestoreAsync(config, plan, () => false, () => Task.FromResult(Supported), Token)).Status);
        Assert.Equal(DesktopModuleRecoveryStatus.Stale,
            (await store.RestoreAsync(config, plan, () => true,
                () => Task.FromResult(Supported with { ProfileType = EConfigType.Custom }), Token)).Status);
        config.GuiItem.BlockManagedTrackingDomains = true;
        Assert.Equal(DesktopModuleRecoveryStatus.Stale,
            (await store.RestoreAsync(config, plan, () => true, () => Task.FromResult(Supported), Token)).Status);
        Assert.Equal(0, calls);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public async Task ImportedAndPermissionMissingCapabilitiesBlockOnlyIncompatibleEnabling()
    {
        var store = Store();
        var config = new Config { GuiItem = new() };
        await SaveThenChange(store, config);
        foreach (var route in new[]
        {
            Supported with { ProfileType = EConfigType.Custom },
            Supported with { Tun = true, TunPermission = false, Platform = "windows" },
        })
        {
            var refused = await store.PreviewAsync(config, Revision(config), route, Token);
            Assert.Equal(DesktopModuleRecoveryStatus.Incompatible, refused.Status);
            Assert.NotNull(refused.Preview);
            Assert.Equal(DesktopModuleRecoveryStatus.Incompatible,
                (await store.RestoreAsync(config, refused.Preview, () => true, () => Task.FromResult(route), Token)).Status);
            Assert.False(config.GuiItem.BlockManagedAdvertisingDomains);
            Assert.False(File.Exists(SettingsPath));
        }

        Assert.Equal(DesktopModuleRecoveryStatus.Saved, await store.SaveAsync(config, Revision(config), Token));
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        var custom = Supported with { ProfileType = EConfigType.Custom };
        var disabling = await store.PreviewAsync(config, Revision(config), custom, Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Preview, disabling.Status);
        Assert.Equal(DesktopModuleRecoveryStatus.Restored,
            (await store.RestoreAsync(config, disabling.Preview!, () => true, () => Task.FromResult(custom), Token)).Status);
        Assert.False(config.GuiItem.BlockManagedAdvertisingDomains);
    }

    [Fact]
    public async Task FinalAtomicPreflightRejectsChangedCheckpointAndRetainsExistingFile()
    {
        await File.WriteAllTextAsync(SettingsPath, "original configuration marker", Token);
        var transaction = new DesktopModulePreferencesTransaction(new AtomicConfigFile());
        var store = Store((config, expected, proposed, route, still, token, confirm) =>
            transaction.WriteVersionAsync(SettingsPath, config, expected, proposed, value => JsonSerializer.Serialize(value),
                still, token, async () =>
                {
                    await File.WriteAllTextAsync(CheckpointPath, DesktopModuleRecovery.Pack(default), token);
                    return await confirm!();
                }));
        var live = new Config { GuiItem = new() };
        var plan = await SaveThenChange(store, live);
        var shouldFail = await store.RestoreAsync(live, plan, () => true, () => Task.FromResult(Supported), Token);
        Assert.Equal(DesktopModuleRecoveryStatus.Stale, shouldFail.Status);
        Assert.Equal("original configuration marker", await File.ReadAllTextAsync(SettingsPath, Token));
        Assert.False(live.GuiItem.BlockManagedAdvertisingDomains);
        Assert.Empty(Directory.GetFiles(_directory, ".dicode-config-*"));
    }

    [Fact]
    public async Task MissingAndCorruptCheckpointsAreDifferentAndDoNotWriteConfig()
    {
        var store = Store();
        var config = new Config { GuiItem = new() };
        Assert.Equal(DesktopModuleRecoveryStatus.Missing, (await store.PreviewAsync(config, Revision(config), Supported, Token)).Status);
        Assert.Equal(DesktopModuleRecoveryStatus.Saved, await store.SaveAsync(config, Revision(config), Token));
        Assert.Equal(DesktopModuleRecoveryStatus.NoChanges, (await store.PreviewAsync(config, Revision(config), Supported, Token)).Status);
        foreach (var bytes in new[]
        {
            "{", new string('x', 1025), "{\"schema\":1,\"schema\":1,\"modules\":{}}",
            "{\"schema\":1,\"modules\":{\"ad_block\":true,\"anti_tracking\":false,\"udp_443_block\":false,\"connection_route_check\":false},\"account\":\"not allowed\"}",
            "{\"schema\":1,\"modules\":{\"ad_block\":true,\"ad_block\":false,\"anti_tracking\":false,\"udp_443_block\":false,\"connection_route_check\":false}}",
            "{\"schema\":1,\"modules\":{\"ad_block\":\"true\",\"anti_tracking\":false,\"udp_443_block\":false,\"connection_route_check\":false}}",
        })
        {
            await File.WriteAllTextAsync(CheckpointPath, bytes, Token);
            var result = await store.PreviewAsync(config, Revision(config), Supported, Token);
            Assert.Equal(DesktopModuleRecoveryStatus.Unavailable, result.Status);
            Assert.Null(result.Preview);
        }
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public async Task PermissionAndPathFailuresLeaveOriginalPayloadUntouched()
    {
        var config = new Config { GuiItem = new() };
        var deny = new DesktopModuleRecovery(() => throw new UnauthorizedAccessException("private filename"),
            new AtomicConfigFile(), (_, _, _, _, _, _, _) => throw new InvalidOperationException("must not commit"));
        Assert.Equal(DesktopModuleRecoveryStatus.Unavailable, await deny.SaveAsync(config, Revision(config), Token));
        Assert.Equal(DesktopModuleRecoveryStatus.Unavailable, (await deny.PreviewAsync(config, Revision(config), Supported, Token)).Status);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CheckpointPath)!);
            var outside = Path.Combine(_directory, "protected.txt");
            await File.WriteAllTextAsync(outside, "unrelated bytes", Token);
            File.CreateSymbolicLink(CheckpointPath, outside);
            var store = Store();
            Assert.Equal(DesktopModuleRecoveryStatus.Unavailable, await store.SaveAsync(config, Revision(config), Token));
            Assert.Equal(DesktopModuleRecoveryStatus.Unavailable, (await store.PreviewAsync(config, Revision(config), Supported, Token)).Status);
            Assert.Equal("unrelated bytes", await File.ReadAllTextAsync(outside, Token));
        }
        Assert.False(File.Exists(SettingsPath));
    }
}
