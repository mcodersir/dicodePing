using System.Text.RegularExpressions;

namespace ServiceLib.Services.CoreConfig;

internal static class ManagedConnectionAdBlock
{
    // Keep this deliberately small and aligned with Android; no generic CDN domains.
    private static readonly string[] Domains =
    [
        "adservice.google.com", "adnxs.com", "adsrvr.org", "doubleclick.net",
        "googleadservices.com", "googlesyndication.com",
    ];

    public static List<string> XrayDomains() => Domains.Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxDomains() =>
        Domains.Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();
}
