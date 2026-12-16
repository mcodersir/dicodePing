using ServiceLib.Helper;
using Xunit;

namespace ServiceLib.Tests.Helper;

public class SrsFileHelperTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("/../../escaped")]
    [InlineData("..\\..\\escaped")]
    [InlineData("../escaped")]
    [InlineData("nested/name")]
    [InlineData("nested\\name")]
    [InlineData("C:evil")]
    [InlineData("cn.")]
    [InlineData("cn ")]
    public void IsSafeRuleSetSegment_UnsafeValue_ReturnsFalse(string? value)
    {
        Assert.False(SrsFileHelper.IsSafeRuleSetSegment(value));
    }

    [Theory]
    [InlineData("geoip")]
    [InlineData("geosite")]
    [InlineData("cn")]
    [InlineData("ir")]
    [InlineData("private")]
    [InlineData("google")]
    [InlineData("geolocation-!cn")]
    [InlineData("category-ads-all")]
    [InlineData("google@cn")]
    public void IsSafeRuleSetSegment_SafeValue_ReturnsTrue(string value)
    {
        Assert.True(SrsFileHelper.IsSafeRuleSetSegment(value));
    }

    [Theory]
    [InlineData("../evil", "cn")]
    [InlineData("geosite ", "cn")]
    [InlineData("geosite", "/../../escaped")]
    [InlineData("geoip", "..\\..\\escaped")]
    [InlineData("geosite", "nested/name")]
    [InlineData("geosite", "cn.")]
    public void TryGetManagedSrsPath_TypeAndName_UnsafeInput_ReturnsFalse(string type, string srsName)
    {
        var srsDir = Path.Combine(Path.GetTempPath(), "dicode-srs-helper-test");
        var ok = SrsFileHelper.TryGetManagedSrsPath(srsDir, type, srsName, out var targetPath);
        Assert.False(ok);
        Assert.Equal(string.Empty, targetPath);
    }

    [Theory]
    [InlineData("geosite-/../../escaped")]
    [InlineData("../outside")]
    [InlineData("nested\\name")]
    [InlineData("geosite-cn.")]
    [InlineData("")]
    public void TryGetManagedSrsPath_CombinedRuleSetName_UnsafeInput_ReturnsFalse(string ruleSetName)
    {
        var srsDir = Path.Combine(Path.GetTempPath(), "dicode-srs-helper-test");
        var ok = SrsFileHelper.TryGetManagedSrsPath(srsDir, ruleSetName, out var targetPath);
        Assert.False(ok);
        Assert.Equal(string.Empty, targetPath);
    }

    [Theory]
    [InlineData("geoip", "ir")]
    [InlineData("geosite", "ir")]
    [InlineData("geosite", "category-ads-all")]
    [InlineData("geosite", "google@cn")]
    public void TryGetManagedSrsPath_SafeInput_ReturnsPathInsideDirectory(string type, string srsName)
    {
        var srsDir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "dicode-srs-helper-test"));
        var ok = SrsFileHelper.TryGetManagedSrsPath(srsDir, type, srsName, out var targetPath);
        Assert.True(ok);
        Assert.Equal($"{type}-{srsName}.srs", Path.GetFileName(targetPath));
        Assert.Equal(
            Path.TrimEndingDirectorySeparator(srsDir),
            Path.GetDirectoryName(targetPath),
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("../evil", "cn")]
    [InlineData("geosite", "/../../escaped")]
    [InlineData("geoip", "..\\..\\escaped")]
    [InlineData("geosite", "cn ")]
    public void GetManagedSrsPath_UnsafeInput_ThrowsInvalidDataException(string type, string srsName)
    {
        var srsDir = Path.Combine(Path.GetTempPath(), "dicode-srs-helper-test");
        Assert.Throws<InvalidDataException>(() => SrsFileHelper.GetManagedSrsPath(srsDir, type, srsName));
    }
}
