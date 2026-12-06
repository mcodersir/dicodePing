namespace ServiceLib.Services;

public enum DesktopConnectionModule { Advertising, Tracking, RouteCheck, Udp443, LocationLab, ConfigValidator, DiagnosticReport, CoreHealthMonitor, ConnectionQualityHistory, Troubleshooter, ManualRouting, SecureDns, SmartCoreSelection, IranSavedRouting, SmartEngine }
public enum DesktopModuleCompatibility
{
    Supported, NoSelection, ImportedJson, ComplexRoute, OtherCore, UnknownContext, AlreadyEnforced, PermissionRequired, NextConnection,
}

/// <summary>Compatibility of the selected next route, never proof of effective runtime policy.</summary>
public readonly record struct DesktopModuleCapability(
    EConfigType? ProfileType, ECoreType? Core, bool Tun, bool UsesFullTemplate, bool Unknown = false,
    bool ManagedElsewhere = false, bool? TunPermission = null, bool RouteMeasurementReady = false,
    bool LocalLabReady = false, string? Platform = null, DesktopCoreSelection? CoreSelection = null)
{
    public DesktopModuleCompatibility Evaluate(DesktopConnectionModule module) =>
        DesktopModuleManager.Instance.Resolve(module, this);

    public static bool AllowsPreference(DesktopModuleCompatibility compatibility) =>
        compatibility is DesktopModuleCompatibility.Supported or DesktopModuleCompatibility.NextConnection;
}

public enum DesktopCoreSelectionReason
{
    BuiltInDefault, ConfiguredDefault, ProfileChoice, VlessCompatibility, ManagedFox,
}

/// <summary>Expected core for a selection, never a connection or performance receipt.</summary>
public readonly record struct DesktopCoreSelection(ECoreType Core, DesktopCoreSelectionReason Reason);
