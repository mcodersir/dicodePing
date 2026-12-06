namespace ServiceLib.Manager;

internal enum DesktopRecoveryExitSource { Primary, Bridge, EntryHop }

internal readonly record struct DesktopRecoveryExit(
    DesktopRecoveryExitSource Source, int ExitCode,
    DesktopCoreExitObservation<ProcessService> Primary = default)
{
    internal static DesktopRecoveryExit FromPrimary(int code, DesktopCoreExitObservation<ProcessService> observation) =>
        new(DesktopRecoveryExitSource.Primary, code, observation);
    internal static DesktopRecoveryExit FromBridge(int code) => new(DesktopRecoveryExitSource.Bridge, code);
    internal static DesktopRecoveryExit FromEntryHop() => new(DesktopRecoveryExitSource.EntryHop, -1);
}

internal enum DesktopRecoveryIntakeDisposition { Legacy, SelectionBound, Stage, Ignore }

internal static class DesktopRecoveryIntake
{
    internal static DesktopRecoveryIntakeDisposition Classify(DesktopRecoveryExit exit)
    {
        if (exit.Source != DesktopRecoveryExitSource.Primary)
            return DesktopRecoveryIntakeDisposition.Legacy;

        return exit.Primary.Kind switch
        {
            DesktopCoreExitKind.DuplicatePrimary or DesktopCoreExitKind.StalePrimary =>
                DesktopRecoveryIntakeDisposition.Ignore,
            DesktopCoreExitKind.ReadyPrimary when exit.Primary.ReadyPrimary?.PreparedConfig?.Core == ECoreType.Xray =>
                DesktopRecoveryIntakeDisposition.Stage,
            DesktopCoreExitKind.ReadyPrimary when exit.Primary.ReadyPrimary?.SelectedProfile is not null =>
                DesktopRecoveryIntakeDisposition.SelectionBound,
            _ => DesktopRecoveryIntakeDisposition.Legacy,
        };
    }

    // Only the existing retry can call this gate. A match is not permission
    // to start a core, and an unavailable observation changes no policy.
    internal static async Task<bool> TryEnterExistingReloadAsync(
        SemaphoreSlim gate, DesktopRecoveryExit exit, Func<bool> isStillRequested, Func<Config> liveConfig,
        Func<DesktopReadyPrimaryExit<ProcessService>, Task<DesktopRecoveryStageResult>> stage)
    {
        await gate.WaitAsync();
        var entered = false;
        try
        {
            var disposition = Classify(exit);
            if (disposition is not (DesktopRecoveryIntakeDisposition.SelectionBound or DesktopRecoveryIntakeDisposition.Stage) ||
                exit.Primary.ReadyPrimary is not { } receipt || receipt.SelectedProfile is not { } selection ||
                !isStillRequested() || !selection.IsCurrent(liveConfig()))
                return false;

            if (disposition == DesktopRecoveryIntakeDisposition.Stage)
            {
                var result = await stage(receipt);
                if (result.Kind is DesktopRecoveryStageKind.Stale or DesktopRecoveryStageKind.MissingProfile or
                    DesktopRecoveryStageKind.NoUniqueActiveRouting or DesktopRecoveryStageKind.ConfigurationChanged or
                    DesktopRecoveryStageKind.Cancelled)
                    return false;
            }

            // TUN and other selection-only routes never render a byte stage.
            entered = isStillRequested() && selection.IsCurrent(liveConfig());
            return entered; // Existing reload now owns the gate on true only.
        }
        finally
        {
            if (!entered) gate.Release();
        }
    }

    internal static async Task<ProfileItem?> ReadExactSelectedProfileAsync(
        DesktopReadyPrimaryExit<ProcessService> receipt, Func<bool> isStillRequested, Func<Config> liveConfig,
        Func<string, Task<ProfileItem?>> exactRead)
    {
        if (receipt.SelectedProfile is not { } selection || !isStillRequested() ||
            !selection.IsCurrent(liveConfig())) return null;

        var node = await exactRead(selection.IndexId);
        return node is not null && string.Equals(node.IndexId, selection.IndexId, StringComparison.Ordinal) &&
            isStillRequested() && selection.IsCurrent(liveConfig()) ? node : null;
    }
}
