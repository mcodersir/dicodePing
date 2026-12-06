namespace ServiceLib.Services;

/// <summary>Most recent app-owned primary process signal, not a route or traffic verdict.</summary>
public enum DesktopPrimaryLifecycle
{
    NoActiveObservation,
    Starting,
    ReadyPointReached,
    ObservedExitBeforeReady,
    ObservedExitAfterReady,
}

public enum DesktopNextRouteFinding
{
    Unverified,
    NoProfile,
    OwnConfiguration,
    ManagedElsewhere,
    CoreNotQualified,
    TunPermissionMissing,
    ManagedFiltersEligible,
}

/// <summary>Independent readouts: no selected-profile identity, endpoints, or assertion that this is the running route.</summary>
public readonly record struct DesktopTroubleshootingSnapshot(
    DesktopPrimaryLifecycle LastPrimaryObservation, DesktopNextRouteFinding SelectedRoute);

public enum DesktopModuleHealth { Materialized, Completed, NoResult, Cancelled, Failed }

public enum DesktopReportExportOutcome { Saved, Cancelled, Failed, Unavailable }

public enum DesktopRouteCheckOutcome { Responded, NoResult, Failed }

// Public projection intentionally omits session, targets and internal wall-clock work time.
public readonly record struct DesktopRouteCheckResult(DesktopRouteCheckOutcome Outcome, int? ResponseTimeMs);

public sealed record DesktopModuleDescriptor(
    string Id, int Version, string Category, string Effect, string Reconnect,
    IReadOnlyList<string> Permissions, IReadOnlyList<string> Dependencies, IReadOnlyList<string> Conflicts,
    bool DefaultEnabled);

public readonly record struct DesktopModuleHealthEntry(
    DesktopConnectionModule Module, DesktopModuleHealth Status, TimeSpan Elapsed, int? ObservedRttMs = null);

/// <summary>Single metadata, compatibility, preference validation and runtime boundary for desktop modules.
/// Qualified rules only hold in-memory boolean choices and never touch imported JSON or OS settings.</summary>
public sealed class DesktopModuleManager
{
    private static readonly IReadOnlyDictionary<DesktopConnectionModule, string> Ids =
        new ReadOnlyDictionary<DesktopConnectionModule, string>(new Dictionary<DesktopConnectionModule, string>
        {
            [DesktopConnectionModule.Advertising] = "ad_block",
            [DesktopConnectionModule.Tracking] = "anti_tracking",
            [DesktopConnectionModule.RouteCheck] = "connection_route_check",
            [DesktopConnectionModule.Udp443] = "udp_443_block",
            [DesktopConnectionModule.LocationLab] = "location_fixture",
            [DesktopConnectionModule.ConfigValidator] = "config_validator",
            [DesktopConnectionModule.DiagnosticReport] = "diagnostic_report",
            [DesktopConnectionModule.CoreHealthMonitor] = "core_health_monitor",
            [DesktopConnectionModule.ConnectionQualityHistory] = "connection_quality_history",
            [DesktopConnectionModule.Troubleshooter] = "troubleshooter",
            [DesktopConnectionModule.ManualRouting] = "routing_rules",
            [DesktopConnectionModule.SecureDns] = "secure_dns",
            [DesktopConnectionModule.SmartCoreSelection] = "smart_core_selection",
            [DesktopConnectionModule.SmartEngine] = "smart_engine",
            [DesktopConnectionModule.IranSavedRouting] = "iran_smart_routing",
        });
    private static readonly DesktopConnectionModule[] PersistentChoices =
    [
        DesktopConnectionModule.Advertising, DesktopConnectionModule.Tracking,
        DesktopConnectionModule.RouteCheck, DesktopConnectionModule.Udp443,
    ];
    private static readonly Lazy<DesktopModuleManager> Singleton = new(
        () => new(ModuleCatalogData514.Json, TimeProvider.System));
    public static DesktopModuleManager Instance => Singleton.Value;

    private sealed record Support(string[] Platform, string[] Mode, string[]? Ownership,
        string[]? Core, string[] Capabilities, string Result);
    private sealed record Binding(DesktopModuleDescriptor Definition, Support[] Support);
    private sealed record Limits(int Work, int Queue, int History, TimeSpan Interval, TimeSpan Timeout);

    private readonly Dictionary<DesktopConnectionModule, Binding> _bindings;
    private readonly Limits? _limits;
    private readonly TimeProvider _clock;
    private readonly object _sync = new();
    private readonly record struct ScopedEntry(long? Session, DesktopModuleHealthEntry Value);
    private Queue<ScopedEntry>? _history;
    private const int RecentRouteCheckLimit = 6;
    private Queue<DesktopRouteCheckResult>? _recentRouteChecks;
    private long _routeCheckHistoryGeneration;
    private SemaphoreSlim? _probeSlots;
    private int _probeCount;
    private long _lastSession;
    private long? _lastProbe;
    private int _labRunning;
    private int _configCheckRunning;
    private int _reportExportRunning;

    internal DesktopModuleManager(string json, TimeProvider clock)
    {
        _clock = clock;
        try
        {
            (_bindings, _limits) = ReadCatalog(json);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or
            KeyNotFoundException or ArgumentException or FormatException or OverflowException)
        {
            // Corrupt local metadata cannot make a capability eligible or block app startup.
            _bindings = [];
            _limits = null;
        }
    }

    public DesktopModuleDescriptor? Describe(DesktopConnectionModule module) =>
        _bindings.GetValueOrDefault(module)?.Definition;

    internal DesktopModuleCompatibility Resolve(DesktopConnectionModule module, DesktopModuleCapability route)
    {
        if (!_bindings.TryGetValue(module, out var binding)) return DesktopModuleCompatibility.UnknownContext;
        var platform = route.Platform ?? (OperatingSystem.IsWindows() ? "windows" :
            OperatingSystem.IsLinux() ? "linux" : OperatingSystem.IsMacOS() ? "macos" : "");
        if (platform is not ("windows" or "linux" or "macos"))
            return DesktopModuleCompatibility.UnknownContext;
        if (module == DesktopConnectionModule.LocationLab)
            return route.LocalLabReady
                ? Match(binding, platform, "local_lab", null, null, ["embedded_local_browser"])
                : DesktopModuleCompatibility.UnknownContext;
        if (module is DesktopConnectionModule.ConfigValidator or DesktopConnectionModule.DiagnosticReport or DesktopConnectionModule.CoreHealthMonitor or DesktopConnectionModule.ConnectionQualityHistory or DesktopConnectionModule.Troubleshooter or DesktopConnectionModule.ManualRouting or DesktopConnectionModule.SecureDns or DesktopConnectionModule.SmartCoreSelection or DesktopConnectionModule.IranSavedRouting or DesktopConnectionModule.SmartEngine)
        {
            string[] required = module switch
            {
                DesktopConnectionModule.ConfigValidator => ["offline_structure_checker", "explicit_module_action"],
                DesktopConnectionModule.DiagnosticReport => ["private_report_writer", "explicit_report_export"],
                DesktopConnectionModule.CoreHealthMonitor => ["owned_primary_lifecycle", "explicit_module_action"],
                DesktopConnectionModule.ConnectionQualityHistory => ["qualified_route_history", "explicit_module_action"],
                DesktopConnectionModule.Troubleshooter => ["owned_primary_lifecycle", "selected_route_readiness", "explicit_module_action"],
                DesktopConnectionModule.ManualRouting => ["existing_manual_routing_editor", "owned_manual_routing_generation", "explicit_module_action"],
                DesktopConnectionModule.SecureDns => ["existing_dns_editor", "owned_encrypted_dns_generation", "explicit_module_action"],
                DesktopConnectionModule.SmartCoreSelection => ["existing_desktop_core_resolver", "explicit_module_action"],
                DesktopConnectionModule.IranSavedRouting => ["desktop_selected_saved_iran_rules", "explicit_module_action"],
                _ => ["owned_desktop_smart_review", "explicit_module_action"],
            };
            return binding.Support.Any(row => row.Platform.Contains(platform, StringComparer.Ordinal) &&
                row.Mode.Contains("local_lab", StringComparer.Ordinal) && row.Ownership is null && row.Core is null &&
                row.Capabilities.Length == required.Length &&
                required.All(c => row.Capabilities.Contains(c, StringComparer.Ordinal)) && row.Result == "code_backed")
                ? DesktopModuleCompatibility.Supported : DesktopModuleCompatibility.UnknownContext;
        }
        if (route.Unknown) return DesktopModuleCompatibility.UnknownContext;
        if (route.ProfileType is null) return DesktopModuleCompatibility.NoSelection;
        var mode = route.Tun ? "tun" : "system_proxy";

        // Independent, consented measurement needs an actual ready local route, not a mutable JSON file.
        if (module == DesktopConnectionModule.RouteCheck && route.RouteMeasurementReady)
            return Match(binding, platform, mode, null, null, ["route_measurement_ready"]);

        if (route.ProfileType is EConfigType.Custom or EConfigType.Outbound || route.UsesFullTemplate)
            return DesktopModuleCompatibility.ImportedJson;
        if (route.ProfileType is EConfigType.ProxyChain or EConfigType.PolicyGroup || route.ManagedElsewhere)
            return DesktopModuleCompatibility.ComplexRoute;
        var core = route.Core switch
        {
            ECoreType.Xray when Global.XraySupportConfigType.Contains(route.ProfileType.Value) => "xray",
            ECoreType.sing_box when Global.SingboxSupportConfigType.Contains(route.ProfileType.Value) => "sing_box",
            _ => null,
        };
        if (core is null) return DesktopModuleCompatibility.OtherCore;
        if (route.Tun && route.TunPermission == false) return DesktopModuleCompatibility.PermissionRequired;

        if (module == DesktopConnectionModule.RouteCheck)
            return Match(binding, platform, mode, null, null, [], pendingCapability: "route_measurement_ready");
        string[] capabilities = route.Tun ? ["generated_route_editor", "tun_permission"] : ["generated_route_editor"];
        return Match(binding, platform, mode, "generated", core, capabilities);
    }

    private static DesktopModuleCompatibility Match(Binding binding, string platform, string mode,
        string? ownership, string? core, string[] capabilities, string? pendingCapability = null)
    {
        var match = binding.Support.FirstOrDefault(row => row.Platform.Contains(platform, StringComparer.Ordinal) &&
            row.Mode.Contains(mode, StringComparer.Ordinal) &&
            (row.Ownership is null || row.Ownership.Contains(ownership, StringComparer.Ordinal)) &&
            (row.Core is null || row.Core.Contains(core, StringComparer.Ordinal)) &&
            row.Capabilities.All(c => capabilities.Contains(c, StringComparer.Ordinal) || c == pendingCapability));
        return match?.Result switch
        {
            "code_backed" when pendingCapability is not null && match.Capabilities.Contains(pendingCapability, StringComparer.Ordinal)
                => DesktopModuleCompatibility.NextConnection,
            "code_backed" => DesktopModuleCompatibility.Supported,
            "already_enforced" => DesktopModuleCompatibility.AlreadyEnforced,
            _ => DesktopModuleCompatibility.UnknownContext,
        };
    }

    public DesktopSmartEnginePreferences ApplyChoice(DesktopSmartEnginePreferences saved, DesktopConnectionModule module,
        bool enabled) => module switch
    {
        DesktopConnectionModule.Advertising => saved with { Advertising = enabled },
        DesktopConnectionModule.Tracking => saved with { Tracking = enabled },
        DesktopConnectionModule.RouteCheck => saved with { RouteCheck = enabled },
        DesktopConnectionModule.Udp443 => saved with { Udp443 = enabled },
        _ => throw new ArgumentOutOfRangeException(nameof(module)),
    };

    internal bool ValidatePreferences(DesktopSmartEnginePreferences prior, DesktopSmartEnginePreferences next,
        DesktopModuleCapability? route = null)
    {
        var modules = PersistentChoices;
        var enabled = modules.Where(next.Get).Select(module => Ids[module]).ToHashSet(StringComparer.Ordinal);
        return modules.All(module =>
        {
            if (prior.Get(module) == next.Get(module) && !next.Get(module)) return true;
            if (!_bindings.TryGetValue(module, out var bound)) return prior.Get(module) == next.Get(module) || !next.Get(module);
            if (!next.Get(module)) return true;
            if (!prior.Get(module) && route.HasValue && !DesktopModuleCapability.AllowsPreference(Resolve(module, route.Value)))
                return false;
            return bound.Definition.Dependencies.All(enabled.Contains) && !bound.Definition.Conflicts.Any(enabled.Contains);
        });
    }

    internal static DesktopModuleCapability FromGeneration(CoreConfigContext context) => new(
        context.Node.ConfigType, context.RunCoreType, context.IsTunEnabled,
        context.FullConfigTemplate is { Enabled: true } template &&
            !string.IsNullOrWhiteSpace(context.IsTunEnabled ? template.TunConfig : template.Config),
        ManagedElsewhere: context.UseEntryHop || IsManagedFox(context.Node),
        Platform: context.IsWindows ? "windows" : context.IsMacOS ? "macos" : context.IsLinux ? "linux" : null);

    public static bool IsManagedFox(ProfileItem node) =>
        node.ConfigType == EConfigType.SOCKS && node.GetProtocolExtra().FoxAccountId is not null;

    internal bool CanChangeManagedFilterExceptions(int previous, int proposed, DesktopModuleCapability route)
    {
        if (!ManagedFilterExceptions.IsValid(proposed)) return false;
        var changed = previous ^ proposed;
        return ((changed & ManagedFilterExceptions.AdvertisingMask) == 0 ||
            Resolve(DesktopConnectionModule.Advertising, route) == DesktopModuleCompatibility.Supported) &&
            ((changed & ManagedFilterExceptions.TrackingMask) == 0 ||
            Resolve(DesktopConnectionModule.Tracking, route) == DesktopModuleCompatibility.Supported);
    }

    internal DesktopSmartEnginePreferences QualifiedRules(CoreConfigContext context, out int exceptions)
    {
        var version = context.AppConfig.GuiItem.ReadModulePreferences();
        var saved = version.Values;
        exceptions = version.ManagedFilterExceptions;
        if (!(saved.Advertising || saved.Tracking || saved.Udp443)) return default;
        var route = FromGeneration(context);
        return new(
            saved.Advertising && Resolve(DesktopConnectionModule.Advertising, route) == DesktopModuleCompatibility.Supported,
            saved.Tracking && Resolve(DesktopConnectionModule.Tracking, route) == DesktopModuleCompatibility.Supported,
            false,
            saved.Udp443 && Resolve(DesktopConnectionModule.Udp443, route) == DesktopModuleCompatibility.Supported);
    }

    // One module materializes one rule, or nothing. No options/network are touched until enabled.
    internal void Materialize<T>(DesktopConnectionModule module, bool enabled, Func<T> make, List<T> rules)
    {
        if (!enabled) return;
        var start = _clock.GetTimestamp();
        try
        {
            var rule = make();
            if (rule is null) throw new InvalidOperationException("Module rule was null.");
            rules.Add(rule);
            Record(module, DesktopModuleHealth.Materialized, start);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Record(module, DesktopModuleHealth.Failed, start);
        }
    }

    public IReadOnlyList<DesktopModuleHealthEntry> ReadHealth(long? session = null)
    {
        lock (_sync) return _history?
            .Where(item => !session.HasValue || item.Session == session)
            .Select(item => item.Value).ToArray() ?? [];
    }

    public bool CanReadRouteHistory =>
        Resolve(DesktopConnectionModule.ConnectionQualityHistory, default) == DesktopModuleCompatibility.Supported;

    public IReadOnlyList<DesktopRouteCheckResult> ReadRecentRouteChecks()
    {
        if (!CanReadRouteHistory) return [];
        lock (_sync) return _recentRouteChecks?.Reverse().ToArray() ?? [];
    }

    public void ClearRecentRouteChecks()
    {
        if (!CanReadRouteHistory) return;
        lock (_sync)
        {
            _routeCheckHistoryGeneration++;
            _recentRouteChecks?.Clear();
            if (_history is { } history)
                _history = new Queue<ScopedEntry>(history.Where(item => item.Value.Module != DesktopConnectionModule.RouteCheck));
        }
    }

    private void Record(DesktopConnectionModule module, DesktopModuleHealth status, long start, int? rttMs = null,
        long? session = null, Func<bool>? scope = null, bool includeInRouteHistory = false,
        long? routeCheckHistoryGeneration = null)
    {
        if (_limits is not { } caps) return;
        lock (_sync)
        {
            if (routeCheckHistoryGeneration.HasValue && routeCheckHistoryGeneration != _routeCheckHistoryGeneration) return;
            if (scope is not null && !scope()) return;
            var history = _history ??= new Queue<ScopedEntry>();
            while (history.Count >= caps.History) history.Dequeue();
            history.Enqueue(new(session, new(module, status, _clock.GetElapsedTime(start), rttMs)));
            if (!includeInRouteHistory || module != DesktopConnectionModule.RouteCheck || session != _lastSession || !CanReadRouteHistory)
                return;
            DesktopRouteCheckResult? recent = status switch
            {
                DesktopModuleHealth.Completed when rttMs is > 0 => new(DesktopRouteCheckOutcome.Responded, rttMs),
                DesktopModuleHealth.NoResult => new(DesktopRouteCheckOutcome.NoResult, null),
                DesktopModuleHealth.Failed => new(DesktopRouteCheckOutcome.Failed, null),
                _ => null,
            };
            if (recent is not { } result) return;
            var routeHistory = _recentRouteChecks ??= new Queue<DesktopRouteCheckResult>(RecentRouteCheckLimit);
            if (routeHistory.Count == RecentRouteCheckLimit) routeHistory.Dequeue();
            routeHistory.Enqueue(result);
        }
    }

    public bool CanCheckConfigStructure =>
        Resolve(DesktopConnectionModule.ConfigValidator, default) == DesktopModuleCompatibility.Supported;

    // Explicit invocation only. Input and structure details never enter module history.
    public Task<OfflineConfigStructureCheck.Result?> CheckConfigStructureAsync(string? input,
        OfflineConfigStructureCheck.Core? core, CancellationToken cancellationToken) =>
        RunConfigStructureCheckAsync(input, core, cancellationToken, OfflineConfigStructureCheck.Check);

    internal async Task<OfflineConfigStructureCheck.Result?> RunConfigStructureCheckAsync(string? input,
        OfflineConfigStructureCheck.Core? core, CancellationToken cancellationToken,
        Func<string?, OfflineConfigStructureCheck.Core?, OfflineConfigStructureCheck.Result> check)
    {
        if (!CanCheckConfigStructure || cancellationToken.IsCancellationRequested) return null;
        if (core is not (OfflineConfigStructureCheck.Core.Xray or OfflineConfigStructureCheck.Core.SingBox))
            return OfflineConfigStructureCheck.Result.CoreRequired;
        if (string.IsNullOrEmpty(input)) return OfflineConfigStructureCheck.Result.InvalidJson;
        if (input.Length > OfflineConfigStructureCheck.MaxUtf8Bytes) return OfflineConfigStructureCheck.Result.TooLarge;
        if (Interlocked.CompareExchange(ref _configCheckRunning, 1, 0) != 0) return null;
        try
        {
            var start = _clock.GetTimestamp();
            // The parser is size/depth-bounded and synchronous; keep the slot until it exits,
            // even if the dialog has already revoked this request.
            var result = await Task.Run(() => check(input, core), cancellationToken).ConfigureAwait(false);
            if (cancellationToken.IsCancellationRequested) return null;
            Record(DesktopConnectionModule.ConfigValidator, DesktopModuleHealth.Completed, start,
                scope: () => !cancellationToken.IsCancellationRequested);
            return cancellationToken.IsCancellationRequested ? null : result;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            // Exception messages can carry pasted text. Never retain or log them.
            return null;
        }
        finally { Volatile.Write(ref _configCheckRunning, 0); }
    }

    public bool CanOpenLocalLab =>
        Resolve(DesktopConnectionModule.LocationLab, new(null, null, false, false, LocalLabReady: true))
            == DesktopModuleCompatibility.Supported;

    public delegate bool LocalLabSubmit(Func<bool> request);

    public async Task<bool> OpenLocalLabAsync(Func<LocalLabSubmit, Task> run)
    {
        if (!CanOpenLocalLab || Interlocked.CompareExchange(ref _labRunning, 1, 0) != 0) return false;
        var scope = new object();
        var open = true;
        var dispatching = false;
        var started = _clock.GetTimestamp();
        bool Submit(Func<bool> request)
        {
            // Callback is synchronous and only submits navigation to the existing test page.
            // It does not get retained and the manager never receives the test point.
            lock (scope)
            {
                if (!open || dispatching) return false;
                dispatching = true;
                var start = _clock.GetTimestamp();
                try
                {
                    bool accepted = request();
                    Record(DesktopConnectionModule.LocationLab,
                        accepted ? DesktopModuleHealth.Completed : DesktopModuleHealth.NoResult, start);
                    return accepted;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
                {
                    Record(DesktopConnectionModule.LocationLab, DesktopModuleHealth.Failed, start);
                    return false;
                }
                finally { dispatching = false; }
            }
        }

        try
        {
            await run(Submit).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Record(DesktopConnectionModule.LocationLab, DesktopModuleHealth.Failed, started);
            return false;
        }
        finally
        {
            lock (scope) open = false;
            Volatile.Write(ref _labRunning, 0);
        }
    }

    public bool CanExportPrivateReport =>
        Resolve(DesktopConnectionModule.DiagnosticReport, default) == DesktopModuleCompatibility.Supported;

    // One explicit export across Logs and Modules, including the picker. The action
    // returns only whether the write finished; the manager never receives archive bytes,
    // paths or storage handles. Cancelled pickers do not create a success receipt.
    public async Task<DesktopReportExportOutcome> ExportPrivateReportAsync(Func<Task<bool>> write)
    {
        if (!CanExportPrivateReport || Interlocked.CompareExchange(ref _reportExportRunning, 1, 0) != 0)
            return DesktopReportExportOutcome.Unavailable;
        var start = _clock.GetTimestamp();
        try
        {
            if (!await write().ConfigureAwait(false)) return DesktopReportExportOutcome.Cancelled;
            Record(DesktopConnectionModule.DiagnosticReport, DesktopModuleHealth.Completed, start);
            return DesktopReportExportOutcome.Saved;
        }
        catch (OperationCanceledException) { return DesktopReportExportOutcome.Cancelled; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Record(DesktopConnectionModule.DiagnosticReport, DesktopModuleHealth.Failed, start);
            return DesktopReportExportOutcome.Failed;
        }
        finally { Volatile.Write(ref _reportExportRunning, 0); }
    }

    public bool CanInspectPrimaryLifecycle =>
        Resolve(DesktopConnectionModule.CoreHealthMonitor, default) == DesktopModuleCompatibility.Supported;

    public DesktopPrimaryLifecycle? InspectPrimaryLifecycle() =>
        InspectPrimaryLifecycle(static () => CoreManager.Instance.ReadPrimaryLifecycle());

    internal DesktopPrimaryLifecycle? InspectPrimaryLifecycle(Func<DesktopPrimaryLifecycle> read)
        => CanInspectPrimaryLifecycle ? read() : null;

    public bool CanInspectTroubleshooting =>
        Resolve(DesktopConnectionModule.Troubleshooter, default) == DesktopModuleCompatibility.Supported;

    public DesktopTroubleshootingSnapshot? InspectTroubleshooting(DesktopModuleCapability route) =>
        InspectTroubleshooting(route, static () => CoreManager.Instance.ReadPrimaryLifecycle());

    internal DesktopTroubleshootingSnapshot? InspectTroubleshooting(DesktopModuleCapability route,
        Func<DesktopPrimaryLifecycle> readPrimaryLifecycle)
    {
        if (Resolve(DesktopConnectionModule.Troubleshooter, route) != DesktopModuleCompatibility.Supported) return null;
        // The known filter decision is about app-issued routing on the selected next connection only.
        var finding = Resolve(DesktopConnectionModule.Advertising, route) switch
        {
            DesktopModuleCompatibility.NoSelection => DesktopNextRouteFinding.NoProfile,
            DesktopModuleCompatibility.ImportedJson => DesktopNextRouteFinding.OwnConfiguration,
            DesktopModuleCompatibility.ComplexRoute => DesktopNextRouteFinding.ManagedElsewhere,
            DesktopModuleCompatibility.OtherCore => DesktopNextRouteFinding.CoreNotQualified,
            DesktopModuleCompatibility.PermissionRequired => DesktopNextRouteFinding.TunPermissionMissing,
            DesktopModuleCompatibility.Supported => DesktopNextRouteFinding.ManagedFiltersEligible,
            _ => DesktopNextRouteFinding.Unverified,
        };
        return new(readPrimaryLifecycle(), finding);
    }

    public bool CanOpenManualRouting =>
        Resolve(DesktopConnectionModule.ManualRouting, default) == DesktopModuleCompatibility.Supported;

    public bool CanInspectSavedIranRouting =>
        Resolve(DesktopConnectionModule.IranSavedRouting, default) == DesktopModuleCompatibility.Supported;

    public DesktopManualRoutingSummary? ReadManualRoutingSummary() =>
        CanOpenManualRouting ? CoreManager.Instance.ReadManualRoutingSummary() : null;

    public bool CanOpenSecureDns =>
        Resolve(DesktopConnectionModule.SecureDns, default) == DesktopModuleCompatibility.Supported;

    public DesktopDnsGenerationSummary? ReadSecureDnsSummary() =>
        CanOpenSecureDns ? CoreManager.Instance.ReadSecureDnsSummary() : null;

    public bool CanReviewSmartEngine =>
        Resolve(DesktopConnectionModule.SmartEngine, default) == DesktopModuleCompatibility.Supported;

    public bool CanInspectCoreSelection =>
        Resolve(DesktopConnectionModule.SmartCoreSelection, default) == DesktopModuleCompatibility.Supported;

    public DesktopCoreSelection? InspectCoreSelection(DesktopModuleCapability route)
    {
        if (Resolve(DesktopConnectionModule.SmartCoreSelection, route) != DesktopModuleCompatibility.Supported ||
            route.Unknown || route.Tun || route.UsesFullTemplate || route.ManagedElsewhere ||
            route.ProfileType is not (EConfigType.VLESS or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks) ||
            route.CoreSelection is not { } choice || choice.Core != route.Core ||
            choice.Core is not (ECoreType.Xray or ECoreType.sing_box) ||
            choice.Reason is DesktopCoreSelectionReason.ManagedFox)
            return null;
        return choice;
    }

    internal async Task<T> RunAutomaticCheckAsync<T>(long session, bool consented, Func<CancellationToken, Task<T>> run,
        Func<T, int?> observedRtt, T fallback, CancellationToken cancellationToken = default,
        Func<bool>? currentConsent = null, Func<T, bool>? includeResultInHistory = null)
    {
        bool StillAllowed() => !cancellationToken.IsCancellationRequested && (currentConsent?.Invoke() ?? true);
        if (!consented || session <= 0 || !_bindings.ContainsKey(DesktopConnectionModule.RouteCheck) ||
            _limits is not { } caps || !StillAllowed())
            return fallback;
        var start = _clock.GetTimestamp();
        SemaphoreSlim slots;
        long historyGeneration;
        lock (_sync)
        {
            if (session <= _lastSession || _probeCount >= caps.Work + caps.Queue ||
                _lastProbe is long previous && _clock.GetElapsedTime(previous, start) < caps.Interval)
                return fallback;
            historyGeneration = _routeCheckHistoryGeneration;
            _lastSession = session;
            _lastProbe = start;
            _probeCount++;
            slots = _probeSlots ??= new SemaphoreSlim(caps.Work, caps.Work);
        }
        var entered = false;
        var invoked = false;
        try
        {
            using var timeout = new CancellationTokenSource(caps.Timeout, _clock);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
            await slots.WaitAsync(cancel.Token).ConfigureAwait(false);
            entered = true;
            // An earlier approval/active session may have changed while waiting for a slot.
            if (!StillAllowed()) return fallback;
            // Do not release a slot until the cancellation-aware callback actually exits.
            invoked = true;
            var result = await run(cancel.Token).ConfigureAwait(false);
            cancel.Token.ThrowIfCancellationRequested();
            if (!StillAllowed()) return fallback;
            var delay = observedRtt(result);
            if (delay is <= 0) delay = null;
            Record(DesktopConnectionModule.RouteCheck, delay.HasValue ? DesktopModuleHealth.Completed :
                DesktopModuleHealth.NoResult, start, delay, session, StillAllowed,
                includeResultInHistory?.Invoke(result) ?? true, historyGeneration);
            return result;
        }
        catch (OperationCanceledException)
        {
            Record(DesktopConnectionModule.RouteCheck, DesktopModuleHealth.Cancelled, start,
                session: session, scope: currentConsent, routeCheckHistoryGeneration: historyGeneration);
            return fallback;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Record(DesktopConnectionModule.RouteCheck, DesktopModuleHealth.Failed, start,
                session: session, scope: StillAllowed, includeInRouteHistory: invoked,
                routeCheckHistoryGeneration: historyGeneration);
            return fallback;
        }
        finally
        {
            if (entered) slots.Release();
            lock (_sync) _probeCount--;
        }
    }

    private static (Dictionary<DesktopConnectionModule, Binding>, Limits) ReadCatalog(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("schema_version").GetInt32() != 1) throw new FormatException("Unexpected catalogue schema.");
        var caps = root.GetProperty("policy");
        int Bounded(string key, int max)
        {
            var value = caps.GetProperty(key).GetInt32();
            return value > 0 && value <= max ? value : throw new FormatException("Unbounded policy value.");
        }
        var limits = new Limits(Bounded("max_health_work", 2), Bounded("max_health_queue", 8),
            Bounded("decision_history_max", 100), TimeSpan.FromSeconds(Math.Max(30, Bounded("min_probe_interval_seconds", 60))),
            TimeSpan.FromSeconds(Bounded("health_timeout_seconds", 5)));
        var all = root.GetProperty("modules").EnumerateArray().ToArray();
        var bindings = new Dictionary<DesktopConnectionModule, Binding>();
        foreach (var (module, id) in Ids)
        {
            var matches = all.Where(item => item.GetProperty("id").GetString() == id).ToArray();
            if (matches.Length != 1) continue;
            var item = matches[0];
            string Read(string key) => item.GetProperty(key).GetString() ?? throw new FormatException("Missing catalogue string.");
            bool explicitAction = module is DesktopConnectionModule.ConfigValidator or DesktopConnectionModule.DiagnosticReport or DesktopConnectionModule.CoreHealthMonitor or DesktopConnectionModule.ConnectionQualityHistory or DesktopConnectionModule.Troubleshooter or DesktopConnectionModule.ManualRouting or DesktopConnectionModule.SecureDns or DesktopConnectionModule.SmartCoreSelection or DesktopConnectionModule.IranSavedRouting or DesktopConnectionModule.SmartEngine;
            if (explicitAction &&
                (!item.TryGetProperty("activation", out var activation) || activation.ValueKind != JsonValueKind.String ||
                 activation.GetString() != "explicit_action")) continue;
            var settings = item.GetProperty("settings").GetProperty("enabled");
            if (settings.GetProperty("type").GetString() != "boolean" || Read("lifecycle") != "lazy") continue;
            var definition = new DesktopModuleDescriptor(id, item.GetProperty("version").GetInt32(), Read("category"),
                Read("effect"), Read("reconnect"), Array.AsReadOnly(Strings(item, "permissions")),
                Array.AsReadOnly(Strings(item, "dependencies")), Array.AsReadOnly(Strings(item, "conflicts")),
                settings.GetProperty("default").GetBoolean());
            if (explicitAction &&
                (definition.Effect != "local_lab" || definition.Reconnect != "none" || definition.DefaultEnabled ||
                 definition.Permissions.Count != 0 || definition.Dependencies.Count != 0 || definition.Conflicts.Count != 0))
                continue;
            var rows = item.GetProperty("support").EnumerateArray().Select(row => new Support(
                Strings(row, "platform"), Strings(row, "mode"), OptionalStrings(row, "ownership"),
                OptionalStrings(row, "core"), Strings(row, "capabilities"), row.GetProperty("result").GetString() ?? "")).ToArray();
            if (definition.Version == 1) bindings.Add(module, new(definition, rows));
        }
        return (bindings, limits);
    }

    private static string[]? OptionalStrings(JsonElement item, string key) =>
        item.GetProperty(key).ValueKind == JsonValueKind.Null ? null : Strings(item, key);

    private static string[] Strings(JsonElement item, string key) =>
        item.GetProperty(key).EnumerateArray().Select(element =>
            element.GetString() ?? throw new FormatException("Missing catalogue string.")).ToArray();
}
