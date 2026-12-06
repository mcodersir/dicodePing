using System.Globalization;
using ServiceLib.Common;
using Xunit;

namespace ServiceLib.Tests;

public sealed class GpsLocationPresetsTests
{
    [Fact]
    public void Search_AcceptsPersianArabicAndLatinVariants()
    {
        var abbas = Assert.Single(GpsLocationPresets.Search("بندر عباس"));
        Assert.Equal(abbas, Assert.Single(GpsLocationPresets.Search("bANDAR abBas")));
        Assert.Equal("بندرعباس", abbas.Label(true));
        Assert.Equal("Bandar Abbas", abbas.Label(false));
        Assert.Equal("Istanbul", Assert.Single(GpsLocationPresets.Search("Turkiye")).English);
        Assert.Equal("Toronto", Assert.Single(GpsLocationPresets.Search("كانادا")).English);
        Assert.Empty(GpsLocationPresets.Search("not a real city"));
    }

    [Fact]
    public void Coordinates_AreValidAndIncludeBothHemispheres()
    {
        var all = GpsLocationPresets.Search("");
        Assert.Equal("Tehran", all[0].English);
        Assert.Equal(all.Count, all.Select(p => p.English).Distinct().Count());
        Assert.All(all, p =>
        {
            Assert.InRange(double.Parse(p.Latitude, CultureInfo.InvariantCulture), -90, 90);
            Assert.InRange(double.Parse(p.Longitude, CultureInfo.InvariantCulture), -180, 180);
        });
        Assert.Equal("-33.8688", Assert.Single(GpsLocationPresets.Search("Sydney")).Latitude);
        Assert.Equal("-74.0060", Assert.Single(GpsLocationPresets.Search("New York")).Longitude);
    }
}
