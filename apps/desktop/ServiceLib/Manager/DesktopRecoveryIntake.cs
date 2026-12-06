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

internal enum DesktopRecoveryIntakeDisposition { Legacy, Stage, Ignore }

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
            _ => DesktopRecoveryIntakeDisposition.Legacy,
        };
    }

    // Only the existing retry can call this gate. A match is not permission
    // to start a core, and an unavailable observation changes no policy.
    internal static async Task<bool> TryEnterExistingReloadAsync(
        SemaphoreSlim gate, DesktopRecoveryExit exit, Func<bool> isStillRequested,
        Func<DesktopReadyPrimaryExit<ProcessService>, Task<DesktopRecoveryStageResult>> stage)
    {
        await gate.WaitAsync();
        var entered = false;
        try
        {
            if (!isStillRequested() || Classify(exit) != DesktopRecoveryIntakeDisposition.Stage)
                return false;

            var result = await stage(exit.Primary.ReadyPrimary!);
            entered = isStillRequested() &&
                result.Kind is not (DesktopRecoveryStageKind.Stale or DesktopRecoveryStageKind.MissingProfile or
                    DesktopRecoveryStageKind.NoUniqueActiveRouting or DesktopRecoveryStageKind.ConfigurationChanged or
                    DesktopRecoveryStageKind.Cancelled);
            return entered; // Existing reload now owns the gate on true only.
        }
        finally
        {
            if (!entered) gate.Release();
        }
    }
}
