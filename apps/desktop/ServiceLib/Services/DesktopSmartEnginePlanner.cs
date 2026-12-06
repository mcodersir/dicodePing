namespace ServiceLib.Services;

public enum DesktopSmartEngineProfile { Performance, Balanced, Security, Stability, Custom }
public enum DesktopSmartEngineTiming { None, NextGeneratedConnection, NextRouteReady }
public enum DesktopSmartEngineEffectiveState { NotObserved }

public readonly record struct DesktopSmartEnginePreferences(
    bool Advertising, bool Tracking, bool RouteCheck, bool Udp443)
{
    public bool Get(DesktopConnectionModule module) => module switch
    {
        DesktopConnectionModule.Advertising => Advertising,
        DesktopConnectionModule.Tracking => Tracking,
        DesktopConnectionModule.RouteCheck => RouteCheck,
        DesktopConnectionModule.Udp443 => Udp443,
        _ => throw new ArgumentOutOfRangeException(nameof(module)),
    };
}

public readonly record struct DesktopSmartEngineProposalRow(
    DesktopConnectionModule Module,
    bool Saved,
    bool? Requested,
    DesktopModuleCompatibility Compatibility,
    bool? EligibleChange,
    DesktopSmartEngineTiming Timing)
{
    // Compatibility describes the selected next route, not the current connection.
    public DesktopSmartEngineEffectiveState Effective => DesktopSmartEngineEffectiveState.NotObserved;
}

public sealed record DesktopSmartEngineProposal(
    DesktopSmartEngineProfile Profile,
    IReadOnlyList<DesktopSmartEngineProposalRow> Rows)
{
    public bool ReconnectAutomatically => false;
    public bool RequiresNewConnectionToTakeEffect =>
        Rows.Any(row => row.Timing == DesktopSmartEngineTiming.NextGeneratedConnection);
}

/// <summary>Builds a preview only. Never writes preferences or invokes either a runtime or a core.</summary>
public static class DesktopSmartEnginePlanner
{
    // Explicit allow-list: a future capability does not automatically become a preset.
    private static readonly DesktopConnectionModule[] Modules =
    [
        DesktopConnectionModule.Advertising,
        DesktopConnectionModule.Tracking,
        DesktopConnectionModule.RouteCheck,
        DesktopConnectionModule.Udp443,
    ];

    public static DesktopSmartEngineProposal Preview(
        DesktopSmartEngineProfile profile, DesktopSmartEnginePreferences saved, DesktopModuleCapability route)
    {
        if (!Enum.IsDefined(profile))
            throw new ArgumentOutOfRangeException(nameof(profile));

        var rows = new DesktopSmartEngineProposalRow[Modules.Length];
        for (var i = 0; i < Modules.Length; i++)
        {
            var module = Modules[i];
            var prior = saved.Get(module);
            var requested = Request(profile, module);
            var compatibility = route.Evaluate(module);
            bool? change = DesktopModuleCapability.AllowsPreference(compatibility) &&
                           requested.HasValue && requested.Value != prior
                ? requested.Value
                : null;
            var timing = !change.HasValue ? DesktopSmartEngineTiming.None :
                module == DesktopConnectionModule.RouteCheck ? DesktopSmartEngineTiming.NextRouteReady :
                DesktopSmartEngineTiming.NextGeneratedConnection;
            rows[i] = new(module, prior, requested, compatibility, change, timing);
        }
        return new(profile, Array.AsReadOnly(rows));
    }

    private static bool? Request(DesktopSmartEngineProfile profile, DesktopConnectionModule module) =>
        (profile, module) switch
        {
            // This is the existing optional post-connect check, never mandatory startup health.
            (DesktopSmartEngineProfile.Performance, DesktopConnectionModule.RouteCheck) => false,
            (DesktopSmartEngineProfile.Balanced or DesktopSmartEngineProfile.Security, DesktopConnectionModule.Advertising) => true,
            (DesktopSmartEngineProfile.Security, DesktopConnectionModule.Tracking) => true,
            (DesktopSmartEngineProfile.Balanced or DesktopSmartEngineProfile.Security or DesktopSmartEngineProfile.Stability,
                DesktopConnectionModule.RouteCheck) => true,
            // Custom and all unspecified preferences are kept verbatim, including manual UDP/443 choices.
            _ => null,
        };
}
