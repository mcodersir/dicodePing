namespace ServiceLib.Handler;

/// <summary>
/// Uses the existing application-config file owner. This is not a new backing store, does not
/// touch imported profile JSON and never changes connection state.
/// </summary>
internal sealed class DesktopModulePreferencesTransaction(AtomicConfigFile file)
{
    internal async Task<bool> WriteAsync(
        string path, Config config, DesktopModulePreferenceVersion expected, DesktopSmartEnginePreferences proposed,
        Func<Config, string> serialize, Func<bool>? sameSelection = null, CancellationToken cancellationToken = default,
        Func<Task<bool>>? confirmBeforeCommit = null)
        => (await WriteVersionAsync(path, config, expected, proposed, serialize, sameSelection, cancellationToken,
            confirmBeforeCommit).ConfigureAwait(false)) is not null;

    internal async Task<DesktopModulePreferenceVersion?> WriteVersionAsync(
        string path, Config config, DesktopModulePreferenceVersion expected, DesktopSmartEnginePreferences proposed,
        Func<Config, string> serialize, Func<bool>? sameSelection = null, CancellationToken cancellationToken = default,
        Func<Task<bool>>? confirmBeforeCommit = null, int? managedFilterExceptions = null)
    {
        var gui = config.GuiItem;
        var exceptions = managedFilterExceptions ?? expected.ManagedFilterExceptions;
        if (!ManagedFilterExceptions.IsValid(exceptions)) return null;
        var next = proposed == expected.Values && exceptions == expected.ManagedFilterExceptions
            ? expected : new DesktopModulePreferenceVersion(proposed, exceptions);
        bool IsCurrent() => ReferenceEquals(gui, config.GuiItem) &&
            ReferenceEquals(expected, gui.ReadModulePreferences()) && (sameSelection?.Invoke() ?? true);
        var saved = await file.WriteAsync(path,
            () => IsCurrent() ? serialize(config.DraftWithModulePreferences(next)) : null,
            cancellationToken, IsCurrent, () => gui.PublishModulePreferences(next), confirmBeforeCommit).ConfigureAwait(false);
        return saved ? next : null;
    }
}
