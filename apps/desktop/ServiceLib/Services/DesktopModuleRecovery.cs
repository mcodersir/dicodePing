using System.Security;

namespace ServiceLib.Services;

public enum DesktopModuleRecoveryStatus { Saved, Preview, Restored, Missing, Unavailable, Stale, Incompatible, NoChanges }

public sealed class DesktopModuleRecoveryPreview
{
    internal DesktopModuleRecoveryPreview(Config config, DesktopModulePreferenceVersion baseline,
        DesktopSmartEnginePreferences checkpoint, DesktopModuleCapability route, string digest)
        => (Owner, Revision, Checkpoint, Route, Digest) = (config, baseline, checkpoint, route, digest);

    internal Config Owner { get; }
    internal DesktopModulePreferenceVersion Revision { get; }
    internal DesktopModuleCapability Route { get; }
    internal string Digest { get; }
    public DesktopSmartEnginePreferences Previous => Revision.Values;
    public DesktopSmartEnginePreferences Checkpoint { get; }
}

public readonly record struct DesktopModuleRecoveryResult(
    DesktopModuleRecoveryStatus Status, DesktopModuleRecoveryPreview? Preview = null,
    DesktopModulePreferenceVersion? RestoredVersion = null);

/// <summary>One manually saved, small local snapshot of four app-owned booleans. This is not a
/// general backup or a claim that the saved settings once worked on a connection.</summary>
public sealed class DesktopModuleRecovery
{
    private static readonly IReadOnlyDictionary<DesktopConnectionModule, string> Fields =
        new ReadOnlyDictionary<DesktopConnectionModule, string>(new Dictionary<DesktopConnectionModule, string>
        {
            [DesktopConnectionModule.Advertising] = "ad_block",
            [DesktopConnectionModule.Tracking] = "anti_tracking",
            [DesktopConnectionModule.Udp443] = "udp_443_block",
            [DesktopConnectionModule.RouteCheck] = "connection_route_check",
        });
    private static readonly Lazy<DesktopModuleRecovery> DefaultStore = new(() => new(
        () => Path.Combine(Utils.StartupPath(), "guiModuleRecovery514", "settings.json"),
        new AtomicConfigFile(), ConfigHandler.CommitDesktopModulePreferences));
    public static DesktopModuleRecovery Instance => DefaultStore.Value;

    internal delegate Task<DesktopModulePreferenceVersion?> CommitPreferences(
        Config config, DesktopModulePreferenceVersion expected, DesktopSmartEnginePreferences proposed,
        DesktopModuleCapability? route, Func<bool>? stillCurrent, CancellationToken token,
        Func<Task<bool>>? confirmBeforeCommit);

    private readonly DesktopModuleManager _modules = DesktopModuleManager.Instance;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string> _path;
    private readonly AtomicConfigFile _file;
    private readonly CommitPreferences _commit;
    private const int Limit = 1024;

    internal DesktopModuleRecovery(Func<string> path, AtomicConfigFile file, CommitPreferences commit)
        => (_path, _file, _commit) = (path, file, commit);

    public Task<DesktopModuleRecoveryStatus> SaveAsync(Config config, DesktopModulePreferenceVersion baseline,
        CancellationToken token = default) => StoreOperationAsync(async () =>
    {
        if (!IsCurrent(config, baseline)) return DesktopModuleRecoveryStatus.Stale;
        if (!HasQualifiedFields() || !_modules.ValidatePreferences(baseline.Values, baseline.Values))
            return DesktopModuleRecoveryStatus.Unavailable;
        var path = PreparePath(create: true);
        var saved = await _file.WriteAsync(path, () => Pack(baseline.Values), token,
            stillValid: () => IsCurrent(config, baseline) && !IsLinkOrDirectory(path)).ConfigureAwait(false);
        return saved ? DesktopModuleRecoveryStatus.Saved :
            IsCurrent(config, baseline) ? DesktopModuleRecoveryStatus.Unavailable : DesktopModuleRecoveryStatus.Stale;
    }, DesktopModuleRecoveryStatus.Unavailable, token);

    public Task<DesktopModuleRecoveryResult> PreviewAsync(Config config, DesktopModulePreferenceVersion baseline,
        DesktopModuleCapability route, CancellationToken token = default) => StoreOperationAsync<DesktopModuleRecoveryResult>(async () =>
    {
        if (!IsCurrent(config, baseline)) return new(DesktopModuleRecoveryStatus.Stale);
        var read = await ReadAsync(token).ConfigureAwait(false);
        if (!IsCurrent(config, baseline)) return new(DesktopModuleRecoveryStatus.Stale);
        if (read is not { } checkpoint) return new(DesktopModuleRecoveryStatus.Missing);
        if (!HasQualifiedFields()) return new(DesktopModuleRecoveryStatus.Unavailable);
        var preview = new DesktopModuleRecoveryPreview(config, baseline, checkpoint.Values, route, checkpoint.Digest);
        var result = preview.Previous == preview.Checkpoint
            ? DesktopModuleRecoveryStatus.NoChanges
            : !_modules.ValidatePreferences(preview.Previous, preview.Checkpoint, route)
                ? DesktopModuleRecoveryStatus.Incompatible : DesktopModuleRecoveryStatus.Preview;
        return new(result, preview);
    }, new(DesktopModuleRecoveryStatus.Unavailable), token);

    public Task<DesktopModuleRecoveryResult> RestoreAsync(Config config, DesktopModuleRecoveryPreview preview,
        Func<bool> sameScope, Func<Task<DesktopModuleCapability>> readScope, CancellationToken token = default)
        => StoreOperationAsync<DesktopModuleRecoveryResult>(async () =>
    {
        bool Current() => ReferenceEquals(config, preview.Owner) && IsCurrent(config, preview.Revision) &&
            !token.IsCancellationRequested && sameScope();

        async Task<DesktopModuleRecoveryStatus> PreflightAsync()
        {
            if (!Current()) return DesktopModuleRecoveryStatus.Stale;
            var checkedScope = await readScope().WaitAsync(TimeSpan.FromSeconds(4), token).ConfigureAwait(false);
            if (!Current() || checkedScope != preview.Route) return DesktopModuleRecoveryStatus.Stale;
            if (!_modules.ValidatePreferences(preview.Previous, preview.Checkpoint, checkedScope))
                return DesktopModuleRecoveryStatus.Incompatible;
            var value = await ReadAsync(token).ConfigureAwait(false);
            return Current() && value is { } saved && saved.Digest == preview.Digest
                ? DesktopModuleRecoveryStatus.Preview : DesktopModuleRecoveryStatus.Stale;
        }

        if (!HasQualifiedFields()) return new(DesktopModuleRecoveryStatus.Unavailable);
        var status = await PreflightAsync().ConfigureAwait(false);
        if (status != DesktopModuleRecoveryStatus.Preview) return new(status);
        if (preview.Previous == preview.Checkpoint) return new(DesktopModuleRecoveryStatus.NoChanges);
        var committed = await _commit(config, preview.Revision, preview.Checkpoint, preview.Route, Current,
            token, async () =>
            {
                status = await PreflightAsync().ConfigureAwait(false);
                return status == DesktopModuleRecoveryStatus.Preview;
            }).ConfigureAwait(false);
        return committed is not null ? new(DesktopModuleRecoveryStatus.Restored, RestoredVersion: committed)
            : new(!Current() ? DesktopModuleRecoveryStatus.Stale :
                status != DesktopModuleRecoveryStatus.Preview ? status : DesktopModuleRecoveryStatus.Unavailable);
    }, new(DesktopModuleRecoveryStatus.Unavailable), token);

    private async Task<T> StoreOperationAsync<T>(Func<Task<T>> work, T fail, CancellationToken token)
    {
        try
        {
            await _gate.WaitAsync(token).ConfigureAwait(false);
            try { return await Task.Run(work, token).ConfigureAwait(false); }
            finally { _gate.Release(); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or
            JsonException or InvalidOperationException or NotSupportedException or TimeoutException or OperationCanceledException)
        {
            // Do not surface filesystem details, previous values, or any tampered content.
            return fail;
        }
    }

    private bool HasQualifiedFields() => Fields.All(pair => _modules.Describe(pair.Key)?.Id == pair.Value);
    private static bool IsCurrent(Config config, DesktopModulePreferenceVersion baseline) =>
        config.GuiItem is { } gui && ReferenceEquals(gui.ReadModulePreferences(), baseline);

    private string PreparePath(bool create)
    {
        var path = Path.GetFullPath(_path());
        var directory = Path.GetDirectoryName(path) ?? throw new IOException("No checkpoint directory.");
        if (IsLinkOrDirectory(directory, directoryAllowed: true)) throw new IOException("Unsafe checkpoint directory.");
        if (create && !Directory.Exists(directory))
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        if (IsLinkOrDirectory(directory, directoryAllowed: true) || IsLinkOrDirectory(path))
            throw new IOException("Unsafe checkpoint location.");
        return path;
    }

    private static bool IsLinkOrDirectory(string path, bool directoryAllowed = false)
    {
        try
        {
            var flags = File.GetAttributes(path);
            return flags.HasFlag(FileAttributes.ReparsePoint) || flags.HasFlag(FileAttributes.Device) ||
                (!directoryAllowed && flags.HasFlag(FileAttributes.Directory)) ||
                (directoryAllowed && !flags.HasFlag(FileAttributes.Directory));
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private async Task<(DesktopSmartEnginePreferences Values, string Digest)?> ReadAsync(CancellationToken token)
    {
        var path = PreparePath(create: false);
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        if (info.Length is < 1 or > Limit || IsLinkOrDirectory(path)) throw new IOException("Invalid checkpoint.");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
            Limit, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var bytes = new byte[Limit + 1];
        var length = await stream.ReadAtLeastAsync(bytes.AsMemory(), bytes.Length, false, token)
            .ConfigureAwait(false);
        if (length is < 1 or > Limit) throw new IOException("Invalid checkpoint length.");
        var payload = bytes.AsMemory(0, length);
        return (Unpack(payload), Convert.ToHexString(SHA256.HashData(payload.Span)));
    }

    internal static string Pack(DesktopSmartEnginePreferences preferences)
    {
        var modules = new JsonObject();
        foreach (var (module, id) in Fields) modules.Add(id, preferences.Get(module));
        return new JsonObject { ["schema"] = 1, ["modules"] = modules }.ToJsonString();
    }

    internal static DesktopSmartEnginePreferences Unpack(ReadOnlyMemory<byte> bytes)
    {
        if (bytes.Length is < 1 or > Limit) throw new JsonException("Invalid checkpoint length.");
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid checkpoint.");
        var outer = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var row in root.EnumerateObject())
            if (!outer.TryAdd(row.Name, row.Value)) throw new JsonException("Repeated checkpoint field.");
        if (outer.Count != 2 || !outer.TryGetValue("schema", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version) || version != 1 || !outer.TryGetValue("modules", out var modules) ||
            modules.ValueKind != JsonValueKind.Object)
            throw new JsonException("Invalid checkpoint header.");
        var values = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var row in modules.EnumerateObject())
        {
            if (!Fields.Values.Contains(row.Name, StringComparer.Ordinal) ||
                row.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !values.TryAdd(row.Name, row.Value.GetBoolean())) throw new JsonException("Invalid module choices.");
        }
        if (values.Count != Fields.Count) throw new JsonException("Incomplete module choices.");
        return new(values[Fields[DesktopConnectionModule.Advertising]], values[Fields[DesktopConnectionModule.Tracking]],
            values[Fields[DesktopConnectionModule.RouteCheck]], values[Fields[DesktopConnectionModule.Udp443]]);
    }
}
