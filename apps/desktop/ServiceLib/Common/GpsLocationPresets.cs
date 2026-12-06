namespace ServiceLib.Common;

/// <summary>Approximate city centres for reproducible tests, not device or account locations.</summary>
public static class GpsLocationPresets
{
    public sealed record Preset(string English, string Persian, string Latitude, string Longitude, string Aliases = "")
    {
        public string Label(bool persian) => persian ? Persian : English;
    }

    private static readonly Preset[] Catalog =
    [
        new("Tehran", "تهران", "35.6892", "51.3890", "Iran ایران"),
        new("Mashhad", "مشهد", "36.2605", "59.6168", "Iran ایران"),
        new("Shiraz", "شیراز", "29.5918", "52.5837", "Iran ایران"),
        new("Isfahan", "اصفهان", "32.6546", "51.6680", "Esfahan Iran ایران"),
        new("Tabriz", "تبریز", "38.0800", "46.2919", "Iran ایران"),
        new("Bandar Abbas", "بندرعباس", "27.1832", "56.2666", "Iran ایران"),
        new("Istanbul", "استانبول", "41.0082", "28.9784", "Türkiye Turkey ترکیه"),
        new("Dubai", "دبی", "25.2048", "55.2708", "UAE امارات"),
        new("Berlin", "برلین", "52.5200", "13.4050", "Germany Deutschland آلمان"),
        new("London", "لندن", "51.5074", "-0.1278", "UK United Kingdom بریتانیا"),
        new("Toronto", "تورنتو", "43.6532", "-79.3832", "Canada کانادا"),
        new("New York", "نیویورک", "40.7128", "-74.0060", "NYC United States آمریکا"),
        new("Tokyo", "توکیو", "35.6762", "139.6503", "Japan ژاپن"),
        new("Sydney", "سیدنی", "-33.8688", "151.2093", "Australia استرالیا"),
    ];

    public static IReadOnlyList<Preset> Search(string? query)
    {
        var key = Normalize(query);
        return (key.Length == 0 ? Catalog.AsEnumerable() : Catalog.Where(preset =>
            Normalize(preset.English).Contains(key, StringComparison.Ordinal) ||
            Normalize(preset.Persian).Contains(key, StringComparison.Ordinal) ||
            Normalize(preset.Aliases).Contains(key, StringComparison.Ordinal))).ToArray();
    }

    private static string Normalize(string? value) => new string((value ?? "").ToLowerInvariant()
        .Normalize(System.Text.NormalizationForm.FormKD).Replace('ي', 'ی').Replace('ى', 'ی').Replace('ك', 'ک')
        .Where(char.IsLetterOrDigit).ToArray());
}
