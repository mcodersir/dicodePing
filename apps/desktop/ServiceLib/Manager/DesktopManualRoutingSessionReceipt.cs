namespace ServiceLib.Manager;

/// <summary>Numeric evidence about a qualified app-generated routing configuration; not proof of rule execution.</summary>
public readonly record struct DesktopManualRoutingSummary(int ConsideredRows, int IncludedRows, int OmittedRows, int OutputRules);

internal sealed class DesktopManualRoutingSessionReceipt<TOwner>(
    TOwner owner, long session, DesktopActiveSelection selection, DesktopManualRoutingSummary summary) where TOwner : class
{
    internal long Session => session;
    internal bool IsCurrent(Config live) => selection.IsCurrent(live);

    internal static DesktopManualRoutingSessionReceipt<TOwner>? Capture(
        TOwner owner, long session, DesktopPreparedPrimaryConfig prepared, string output, string launchSource,
        DesktopManualRoutingGeneration generated, Config live)
    {
        if (session <= 0 || prepared.Core is not (ECoreType.Xray or ECoreType.sing_box) ||
            !prepared.IsCurrent(live) || !string.Equals(output, launchSource, StringComparison.Ordinal))
            return null;
        if (generated.ConsideredRows is < 0 or > 256 || generated.IncludedRows is < 0 ||
            generated.IncludedRows > generated.ConsideredRows ||
            generated.OmittedRows != generated.ConsideredRows - generated.IncludedRows ||
            generated.OutputRules < generated.IncludedRows || generated.OutputRules > 512 ||
            (generated.IncludedRows == 0 && generated.OutputRules != 0))
            return null;
        return new(owner, session, prepared.Selection, new(
            generated.ConsideredRows, generated.IncludedRows, generated.OmittedRows, generated.OutputRules));
    }

    internal DesktopManualRoutingSummary? Read(TOwner? currentOwner, long currentSession, bool appMarksRunning, Config live) =>
        appMarksRunning && currentSession == session && ReferenceEquals(owner, currentOwner) && IsCurrent(live)
            ? summary : null;
}
