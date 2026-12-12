namespace ServiceLib.Models.Dto;

internal class IPAPIInfo
{
    public string? ip { get; set; }
    public string? clientIp { get; set; }
    public string? ip_addr { get; set; }
    public string? query { get; set; }
    public string? country { get; set; }
    public string? country_name { get; set; }
    public string? country_code { get; set; }
    public string? countryCode { get; set; }
    public string? city { get; set; }
    public string? region { get; set; }
    public double? latitude { get; set; }
    public double? lat { get; set; }
    public double? longitude { get; set; }
    public double? lon { get; set; }
    public string? loc { get; set; }
    public LocationInfo? location { get; set; }
}

public class LocationInfo
{
    public string? country_code { get; set; }
    public string? city { get; set; }
    public double? latitude { get; set; }
    public double? longitude { get; set; }
}

public readonly record struct IpInfoResult(string Country, string? Ip)
{
    public override string ToString()
    {
        var emoji = Country.CountryToEmoji() ?? "🏳️";
        return $"{emoji} {Country.ToUpperInvariant()}  {Ip}";
    }
}
