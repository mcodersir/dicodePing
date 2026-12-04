using System.Text.RegularExpressions;

namespace ServiceLib.Services.CoreConfig;

internal static class ManagedConnectionAdBlock
{
    // Keep this deliberately small and aligned with Android; no generic CDN domains.
    private static readonly string[] Domains =
    [
        "aax.amazon-adsystem.com", "adnxs.com", "ads.pubmatic.com", "adservice.google.com",
        "adsrvr.org", "doubleclick.net", "googleadservices.com", "googlesyndication.com",
    ];

    private static readonly string[] TrackingDomains =
    [
        "app-measurement.com", "browser-intake-datadoghq.com", "google-analytics.com",
        "hotjar.io", "metrics.icloud.com", "segment.io",
    ];

    public static List<string> XrayTrackingDomains() =>
        TrackingDomains.Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxTrackingDomains() =>
        TrackingDomains.Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();

    public static List<string> XrayDomains() => Domains.Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxDomains() =>
        Domains.Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();
}
