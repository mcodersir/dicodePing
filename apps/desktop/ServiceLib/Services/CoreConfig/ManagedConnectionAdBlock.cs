namespace ServiceLib.Services.CoreConfig;

public readonly record struct ManagedFilterFamily(string Domain, bool Tracking, int Mask);

/// <summary>Stable built-in family bits, shared in order with Android. Leave existing bit positions unchanged.</summary>
public static class ManagedFilterExceptions
{
    private static readonly string[] Advertising =
    [
        "aax.amazon-adsystem.com", "adnxs.com", "ads.pubmatic.com", "adservice.google.com",
        "adsrvr.org", "doubleclick.net", "googleadservices.com", "googlesyndication.com",
    ];

    private static readonly string[] Tracking =
    [
        "app-measurement.com", "browser-intake-datadoghq.com", "google-analytics.com",
        "hotjar.io", "metrics.icloud.com", "segment.io",
    ];

    public const int AdvertisingMask = 0xff;
    public const int TrackingMask = 0x3f00;
    public const int FullMask = AdvertisingMask | TrackingMask;

    public static IReadOnlyList<ManagedFilterFamily> Families { get; } = Array.AsReadOnly(
        Advertising.Select((domain, index) => new ManagedFilterFamily(domain, false, 1 << index))
            .Concat(Tracking.Select((domain, index) => new ManagedFilterFamily(domain, true, 1 << (index + 8))))
            .ToArray());

    public static bool IsValid(int mask) => (mask & ~FullMask) == 0;
    internal static int SafeMask(int mask) => IsValid(mask) ? mask : 0;
}

internal static class ManagedConnectionAdBlock
{
    internal static bool HasRemaining(int exceptions, bool tracking)
    {
        var scope = tracking ? ManagedFilterExceptions.TrackingMask : ManagedFilterExceptions.AdvertisingMask;
        return (ManagedFilterExceptions.SafeMask(exceptions) & scope) != scope;
    }

    private static IEnumerable<string> Remaining(int exceptions, bool tracking) =>
        ManagedFilterExceptions.Families.Where(family => family.Tracking == tracking &&
            (ManagedFilterExceptions.SafeMask(exceptions) & family.Mask) == 0).Select(family => family.Domain);

    public static List<string> XrayTrackingDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: true).Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxTrackingDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: true).Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();

    public static List<string> XrayDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: false).Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: false).Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();

    private static readonly string[] ThreatDomains =
    [
        "authedmine.com", "coin-hive.com", "coinhive.com", "coinimp.com",
        "crypto-loot.com", "cryptoloot.pro", "jsecoin.com", "minero.cc",
        "ppoi.org", "webminepool.com",
    ];

    public static List<string> XrayThreatDomains() =>
        ThreatDomains.Select(domain => "domain:" + domain).ToList();

    public static List<string> SingboxThreatDomains() =>
        ThreatDomains.Select(domain => $@"(?i)(^|\.){Regex.Escape(domain)}\.?$").ToList();

    public static List<string> ClashDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: false).ToList();

    public static List<string> ClashTrackingDomains(int exceptions = 0) =>
        Remaining(exceptions, tracking: true).ToList();

    public static IReadOnlyList<string> ClashThreatDomains() => ThreatDomains;

    public static List<string> LocalPrivateCidrs() =>
    [
        "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16",
        "169.254.0.0/16", "fc00::/7", "fe80::/10",
    ];

    private static readonly string[] IranExtraDomains =
    [
        "digikala.com", "aparat.com", "filimo.com", "telewebion.com",
        "varzesh3.com", "tarafdari.com", "sheypoor.com", "yasdl.com",
        "downloadha.com", "sarzamindownload.com", "fidibo.com", "taaghche.com",
        "neshan.org", "paziresh24.com", "mrbilit.com", "bale.ai",
        "eitaa.com", "gap.im", "igap.net", "arvancloud.com",
        "parspack.com", "iranhost.com", "iranserver.com",
    ];

    public static List<string> XrayIranDomains(bool includeGeosite)
    {
        var list = new List<string>(IranExtraDomains.Length + 2) { "domain:ir" };
        if (includeGeosite)
        {
            list.Add("geosite:category-ir");
        }
        foreach (var domain in IranExtraDomains)
        {
            list.Add("domain:" + domain);
        }
        return list;
    }

    public static List<string> SingboxIranDomainSuffixes()
    {
        var list = new List<string>(IranExtraDomains.Length + 1) { ".ir" };
        foreach (var domain in IranExtraDomains)
        {
            list.Add("." + domain);
        }
        return list;
    }

    public static List<string> ClashIranDomainSuffixes()
    {
        var list = new List<string>(IranExtraDomains.Length + 1) { "ir" };
        list.AddRange(IranExtraDomains);
        return list;
    }
}
