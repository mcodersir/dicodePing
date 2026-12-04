using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ServiceLib.Common;

/// <summary>Only explicitly selected synthetic GPS lab coordinates. Never reads the OS location.</summary>
public readonly record struct GpsLabPoint
{
    private static readonly Regex Decimal = new(@"\A[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)\z",
        RegexOptions.CultureInvariant);

    private GpsLabPoint(double latitude, double longitude) => (Latitude, Longitude) = (latitude, longitude);
    public double Latitude { get; }
    public double Longitude { get; }

    public static bool TryParse(string? latitude, string? longitude, out GpsLabPoint point)
    {
        if (TryNumber(latitude, -90, 90, out double y) && TryNumber(longitude, -180, 180, out double x))
        {
            point = new(y, x);
            return true;
        }
        point = default;
        return false;
    }

    public static bool TryAccuracy(string? raw, out double value) => TryNumber(raw, 0, 100000, out value);

    private static bool TryNumber(string? raw, double low, double high, out double value)
    {
        var normalized = (raw ?? "").Trim().Replace('٫', '.').Replace('−', '-');
        for (int i = 0; i < 10; i++)
            normalized = normalized.Replace((char)('۰' + i), (char)('0' + i)).Replace((char)('٠' + i), (char)('0' + i));
        value = 0;
        return normalized.Length <= 24 && Decimal.IsMatch(normalized) &&
            double.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value >= low && value <= high;
    }

    public static GpsLabPoint? FromMap(double x, double y) => x is >= 0 and <= 1 && y is >= 0 and <= 1
        ? new GpsLabPoint(Math.Round(90 - 180 * y, 5), Math.Round(360 * x - 180, 5))
        : null;

    public (double X, double Y) Project() => ((Longitude + 180) / 360, (90 - Latitude) / 180);
    public static string Input(double value)
    {
        string formatted = value.ToString("F5", CultureInfo.InvariantCulture);
        return formatted == "-0.00000" ? "0.00000" : formatted;
    }
    internal (string Latitude, string Longitude) Key => (Input(Latitude), Input(Longitude));
}

public sealed class GpsLabPoints
{
    public const int Limit = 8;
    public const int MaxBytes = 1024;
    private readonly List<GpsLabPoint> _favorites = [];
    private readonly List<GpsLabPoint> _recent = [];
    public IReadOnlyList<GpsLabPoint> Favorites => _favorites.AsReadOnly();
    public IReadOnlyList<GpsLabPoint> Recent => _recent.AsReadOnly();

    public bool IsFavorite(GpsLabPoint point) => _favorites.Exists(p => p.Key == point.Key);

    public void ToggleFavorite(GpsLabPoint point)
    {
        if (_favorites.RemoveAll(p => p.Key == point.Key) == 0) Put(_favorites, point);
    }

    public void RecordSuccessfulTest(GpsLabPoint point) => Put(_recent, point);
    public void ClearHistory() => _recent.Clear();

    private static void Put(List<GpsLabPoint> list, GpsLabPoint point)
    {
        list.RemoveAll(p => p.Key == point.Key);
        list.Insert(0, point);
        if (list.Count > Limit) list.RemoveAt(Limit);
    }

    public string Serialize()
    {
        var text = new StringBuilder();
        void Append(char kind, List<GpsLabPoint> points)
        {
            foreach (var p in points) text.Append(kind).Append(' ').Append(GpsLabPoint.Input(p.Latitude))
                .Append(' ').Append(GpsLabPoint.Input(p.Longitude)).Append('\n');
        }
        Append('F', _favorites);
        Append('H', _recent);
        return text.ToString();
    }

    public static GpsLabPoints Parse(string source)
    {
        var empty = new GpsLabPoints();
        if (source.Length > MaxBytes || source.Any(c => c != '\n' && c is < ' ' or > '~')) return empty;
        var points = new GpsLabPoints();
        string[] lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string row = lines[i];
            if (row.Length == 0 && i == lines.Length - 1) break;
            string[] fields = row.Split(' ');
            if (fields.Length != 3 || !GpsLabPoint.TryParse(fields[1], fields[2], out var point) ||
                fields[1] != GpsLabPoint.Input(point.Latitude) || fields[2] != GpsLabPoint.Input(point.Longitude)) return empty;
            var target = fields[0] switch { "F" => points._favorites, "H" => points._recent, _ => null };
            if (target is null || target.Count >= Limit || target.Any(p => p.Key == point.Key)) return empty;
            target.Add(point);
        }
        return points;
    }
}
