namespace ServiceLib.Models.Configs;

[Serializable]
public class CoreBasicItem
{
    public bool LogEnabled { get; set; }

    public string Loglevel { get; set; }

    public string DefFingerprint { get; set; }

    public string DefUserAgent { get; set; }

    public string? SendThrough { get; set; }

    public string? BindInterface { get; set; }

    public bool SniBlockBypass { get; set; }
    public bool EnableFragment { get; set; }

    public bool EnableFinalFragment { get; set; }

    public bool EnableCacheFile4Sbox { get; set; } = true;
}

[Serializable]
public class InItem
{
    public int LocalPort { get; set; }
    public string Protocol { get; set; }
    public bool UdpEnabled { get; set; }
    public bool SniffingEnabled { get; set; } = true;
    // PattN: quic sniffing is on by default
    public List<string>? DestOverride { get; set; } = ["http", "tls", "quic"];
    public bool RouteOnly { get; set; }
    public bool AllowLANConn { get; set; }
    public bool NewPort4LAN { get; set; }
    public string User { get; set; }
    public string Pass { get; set; }
    public bool SecondLocalPortEnabled { get; set; }
}

[Serializable]
public class KcpItem
{
    public int Mtu { get; set; }

    public int Tti { get; set; }

    public int UplinkCapacity { get; set; }

    public int DownlinkCapacity { get; set; }

    public int CwndMultiplier { get; set; }

    public int MaxSendingWindow { get; set; }
}

[Serializable]
public class GrpcItem
{
    public int? IdleTimeout { get; set; }
    public int? HealthCheckTimeout { get; set; }
    public bool? PermitWithoutStream { get; set; }
    public int? InitialWindowsSize { get; set; }
}

[Serializable]
public class GUIItem
{
    public bool AutoRun { get; set; }
    public bool EnableStatistics { get; set; }
    public bool DisplayRealTimeSpeed { get; set; }
    public bool KeepOlderDedupl { get; set; }
    public int AutoUpdateInterval { get; set; } = 24;
    public int TrayMenuServersLimit { get; set; } = 20;
    public bool EnableHWA { get; set; } = false;
    public bool EnableLog { get; set; } = true;
    public bool AutoTestDefaultSubscription { get; set; } = false;
    public bool AutoTestDefaultDisabled5195 { get; set; }
    private DesktopModulePreferenceVersion _desktopModules = new(new(false, false, true, false));

    // Keep the existing JSON keys for upgrades.
    public bool RouteCheckDefault515Applied { get; set; }
    public bool LegacyWindowsModeApplied { get; set; }
    public string? LastSeenWhatsNewVersion { get; set; }
    public bool BlockThreatDomains { get; set; }
    public bool ProtectIpv6Leak { get; set; }
    public bool EnableIranSmartRouting { get; set; }
    public bool AllowLocalNetworkAccess { get; set; }
    public bool AutoWarpFallbackEnabled { get; set; } = true;
    public bool GpsSpoofingEnabled { get; set; }
    public string GpsSpoofingMode { get; set; } = "exit-ip";
    public double GpsLatitude { get; set; } = 35.6892;
    public double GpsLongitude { get; set; } = 51.3890;
    public double GpsAccuracyMeters { get; set; } = 20;
    public string GpsLocationLabel { get; set; } = "";
    public bool BlockManagedAdvertisingDomains
    {
        get => ReadModulePreferences().Values.Advertising;
        set => SetLegacyModuleProperty(v => v with { Advertising = value });
    }
    public bool BlockManagedTrackingDomains
    {
        get => ReadModulePreferences().Values.Tracking;
        set => SetLegacyModuleProperty(v => v with { Tracking = value });
    }
    public bool BlockManagedUdp443
    {
        get => ReadModulePreferences().Values.Udp443;
        set => SetLegacyModuleProperty(v => v with { Udp443 = value });
    }
    public bool AutoCheckConnectedRoute
    {
        get => ReadModulePreferences().Values.RouteCheck;
        set => SetLegacyModuleProperty(v => v with { RouteCheck = value });
    }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ManagedFilterExceptionMask
    {
        get => ReadModulePreferences().ManagedFilterExceptions;
        set
        {
            var mask = ManagedFilterExceptions.SafeMask(value);
            while (true)
            {
                var old = ReadModulePreferences();
                if (old.ManagedFilterExceptions == mask ||
                    Interlocked.CompareExchange(ref _desktopModules, new DesktopModulePreferenceVersion(old.Values, mask), old) == old)
                    return;
            }
        }
    }

    /// <summary>A single immutable view for an operation. Save UI changes through ConfigHandler.</summary>
    public DesktopModulePreferenceVersion ReadModulePreferences() => Volatile.Read(ref _desktopModules);

    private void SetLegacyModuleProperty(Func<DesktopSmartEnginePreferences, DesktopSmartEnginePreferences> update)
    {
        while (true)
        {
            var old = ReadModulePreferences();
            var next = update(old.Values);
            if (next == old.Values ||
                Interlocked.CompareExchange(ref _desktopModules, new DesktopModulePreferenceVersion(next, old.ManagedFilterExceptions), old) == old)
                return;
        }
    }

    internal GUIItem DraftWithModulePreferences(DesktopModulePreferenceVersion draft)
    {
        var copy = (GUIItem)MemberwiseClone();
        copy._desktopModules = draft;
        return copy;
    }

    internal void PublishModulePreferences(DesktopModulePreferenceVersion saved) => Volatile.Write(ref _desktopModules, saved);
    public bool SubscriptionsSplit497 { get; set; }
    public bool ServerlessProvisioned4998 { get; set; }
    public string? RootCertProvider { get; set; }
}

[Serializable]
public class MsgUIItem
{
    public string? MainMsgFilter { get; set; }
    public bool? AutoRefresh { get; set; }
}

[Serializable]
public class UIItem
{
    public bool EnableAutoAdjustMainLvColWidth { get; set; }
    public int MainGirdHeight1 { get; set; }
    public int MainGirdHeight2 { get; set; }
    public EGirdOrientation MainGirdOrientation { get; set; } = EGirdOrientation.Vertical;
    public string? ColorPrimaryName { get; set; }
    public string? CurrentTheme { get; set; }
    public string? AppearanceStyle { get; set; }
    public string CurrentLanguage { get; set; }
    public int PersianDefaultRevision { get; set; }
    public string CurrentFontFamily { get; set; }
    public int CurrentFontSize { get; set; }
    public bool EnableDragDropSort { get; set; }
    public bool DoubleClick2Activate { get; set; }
    public bool AutoHideStartup { get; set; }
    public bool Hide2TrayWhenClose { get; set; }
    public bool MacOSShowInDock { get; set; }
    public List<ColumnItem> MainColumnItem { get; set; }
    public List<WindowSizeItem> WindowSizeItem { get; set; }
    public bool HideColumnIpInfo { get; set; }
    public string DesktopPage { get; set; } = "home";
}

[Serializable]
public class ConstItem
{
    public string? SubConvertUrl { get; set; }
    public string? GeoSourceUrl { get; set; }
    public string? SrsSourceUrl { get; set; }
    public string? RouteRulesTemplateSourceUrl { get; set; }
}

[Serializable]
public class KeyEventItem
{
    public EGlobalHotkey EGlobalHotkey { get; set; }

    public bool Alt { get; set; }

    public bool Control { get; set; }

    public bool Shift { get; set; }

    public int? KeyCode { get; set; }
}

[Serializable]
public class CoreTypeItem
{
    public EConfigType ConfigType { get; set; }

    public ECoreType CoreType { get; set; }
}

[Serializable]
public class TunModeItem
{
    public bool EnableTun { get; set; }
    public bool UseSystemProxyMode { get; set; }
    public bool AutoRoute { get; set; } = true;
    public bool StrictRoute { get; set; } = true;
    public string Stack { get; set; } = "mixed";
    public int Mtu { get; set; }
    public bool EnableIPv6Address { get; set; }
    public string IcmpRouting { get; set; }
    // PattN: default to Xray's native TUN inbound; sing-box legacy protect is opt-in
    public bool EnableLegacyProtect { get; set; }
    // Preserve the established behavior for existing configurations.
    public bool AutoSystemDnsToGateway { get; set; } = true;
    // null inherits the local proxy inbound setting; filters still require RouteOnly.
    public bool? XrayRouteOnly { get; set; }
    public List<string>? RouteExcludeAddress { get; set; }
    public string IPv4Address { get; set; }
    public string IPv6Address { get; set; }
}

[Serializable]
public class SpeedTestItem
{
    public int SpeedTestTimeout { get; set; }
    public string SpeedTestUrl { get; set; }
    public string SpeedPingTestUrl { get; set; }
    public int MixedConcurrencyCount { get; set; }
    public string IPAPIUrl { get; set; }
    public string UdpTestTarget { get; set; }
    public int? SpeedTestPageSize { get; set; }
    public int? SpeedTestDelayInterval { get; set; }
}

[Serializable]
public class RoutingBasicItem
{
    public string DomainStrategy { get; set; }
    public string DomainStrategy4Singbox { get; set; }
    public string RoutingIndexId { get; set; }
    public string DomainFilterMode { get; set; } = "off";
    public List<string> DomainFilterList { get; set; } = [];
}

[Serializable]
public class ColumnItem
{
    public string Name { get; set; }
    public int Width { get; set; }
    public int Index { get; set; }
}

[Serializable]
public class Mux4RayItem
{
    public int? Concurrency { get; set; }
    public int? XudpConcurrency { get; set; }
    public string? XudpProxyUDP443 { get; set; }
}

[Serializable]
public class Mux4SboxItem
{
    public string Protocol { get; set; }
    public int MaxConnections { get; set; }
    public bool? Padding { get; set; }
}

[Serializable]
public class HysteriaItem
{
    public int UpMbps { get; set; }
    public int DownMbps { get; set; }
    public int HopInterval { get; set; } = Global.Hysteria2DefaultHopInt;
}

[Serializable]
public class ClashUIItem
{
    public bool EnableIPv6 { get; set; }
    public bool EnableMixinContent { get; set; }
    public int ProxiesSorting { get; set; }
    public bool ProxiesAutoRefresh { get; set; }
    public int ProxiesRefreshInterval { get; set; } = 2;
    public bool ConnectionsAutoRefresh { get; set; }
    public int ConnectionsRefreshInterval { get; set; } = 2;
    public List<ColumnItem> ConnectionsColumnItem { get; set; }
}

[Serializable]
public class SystemProxyItem
{
    public ESysProxyType SysProxyType { get; set; }
    public string SystemProxyExceptions { get; set; }
    public bool NotProxyLocalAddress { get; set; } = true;
    public string SystemProxyAdvancedProtocol { get; set; }
    public string? CustomSystemProxyPacPath { get; set; }
    public string? CustomSystemProxyScriptPath { get; set; }
}

[Serializable]
public class WebDavItem : EditorBindableModel
{
    public string? Url { get => field; set => SetEditorProperty(ref field, value); }
    public string? UserName { get => field; set => SetEditorProperty(ref field, value); }
    public string? Password { get => field; set => SetEditorProperty(ref field, value); }
    public string? DirName { get => field; set => SetEditorProperty(ref field, value); }
}

[Serializable]
public class CheckUpdateItem
{
    // DicodePing is currently published through its own prerelease channel.
    public bool UpdateViaProxy { get; set; } = true;
    public bool CheckPreReleaseUpdate { get; set; } = true;
    public List<string>? SelectedCoreTypes { get; set; }
    public List<string>? CheckPreReleaseCoreTypes { get; set; }
}

[Serializable]
public class Fragment4RayItem
{
    public string? Packets { get; set; }
    public List<string>? Lengths { get; set; }
    public List<string>? Delays { get; set; }
    public string? MaxSplit { get; set; }

    // For migration from old version, remove those properties in the future
    public string? Length { get; set; }

    public string? Interval { get; set; }
    // migration end
}

[Serializable]
public class WindowSizeItem
{
    public string TypeName { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

[Serializable]
public class SimpleDNSItem
{
    public bool? UseSystemHosts { get; set; }
    public bool? AddCommonHosts { get; set; }
    public bool? FakeIP { get; set; }
    public string? FakeIPRange { get; set; }
    public bool? BlockAAAAQuery { get; set; }
    public bool? GlobalFakeIp { get; set; }
    public bool? BlockBindingQuery { get; set; }
    public string? DirectDNS { get; set; }
    public string? RemoteDNS { get; set; }
    public string? BootstrapDNS { get; set; }
    public string? Strategy4Freedom { get; set; }
    public string? Strategy4Proxy { get; set; }
    public string? Strategy4ProxyDial { get; set; }
    public bool? ServeStale { get; set; }
    public bool? ParallelQuery { get; set; }
    public string? Hosts { get; set; }
    public string? DirectExpectedIPs { get; set; }
    public bool? EnableHappyEyeballs { get; set; }
}

[Serializable]
public class HappyEyeballs4RayItem
{
    public int? TryDelayMs { get; set; }
    public bool? PrioritizeIPv6 { get; set; }
    public int? Interleave { get; set; }
    public int? MaxConcurrentTry { get; set; }
}

/// <summary>
///     Services probed by the sanctions reachability check. An empty list falls
///     back to the built-in defaults, so existing configurations keep working.
/// </summary>
public class SanctionsItem
{
    public List<SanctionServiceItem>? Services { get; set; }

    /// <summary>Per-request timeout for each probe, in seconds.</summary>
    public int TimeoutSeconds { get; set; } = 9;
}

public class SanctionServiceItem
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Probe URL; a 2xx-499 response (except 403/451) counts as reachable.</summary>
    public string Url { get; set; } = string.Empty;

    /// <summary>Strict services weigh the verdict double and gate the accessible verdict.</summary>
    public bool Strict { get; set; }

    public bool Enabled { get; set; } = true;
}
