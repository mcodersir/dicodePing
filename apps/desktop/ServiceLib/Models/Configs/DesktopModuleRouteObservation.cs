namespace ServiceLib.Models.Configs;

/// <summary>Process-local observation for a reviewed module setting. It does
/// not capture profile content or grant permission to start a connection.</summary>
public readonly struct DesktopModuleRouteObservation
{
    private readonly DesktopActiveSelection _selection;
    public string? Selected => _selection.IndexId;
    public bool Tun { get; }

    private DesktopModuleRouteObservation(Config config)
    {
        _selection = config.ReadActiveSelection();
        Tun = config.TunModeItem?.EnableTun == true && config.TunModeItem?.UseSystemProxyMode != true;
    }

    public static DesktopModuleRouteObservation Capture(Config config) => new(config);

    public bool IsCurrent(Config? live) => _selection.IsCurrent(live) &&
        Tun == (live?.TunModeItem?.EnableTun == true && live?.TunModeItem?.UseSystemProxyMode != true);
}
