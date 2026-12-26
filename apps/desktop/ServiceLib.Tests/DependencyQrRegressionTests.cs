using Xunit;

namespace ServiceLib.Tests;

public class DependencyQrRegressionTests
{
    [Theory]
    [InlineData("https://example.test/fixture?q=test")]
    [InlineData("https://example.test/fixture#دیکد پینگ")]
    public void SyntheticShareQrRoundTrips(string value)
    {
        var encoded = QRCodeUtils.GenQRCode(value);
        Assert.NotNull(encoded);
        Assert.True(encoded.Length > 8);
        Assert.Equal(value, QRCodeUtils.ParseBarcode(encoded));
    }

    [Fact]
    public void EmptyQrIsNotGenerated()
    {
        Assert.Null(QRCodeUtils.GenQRCode(null));
        Assert.Null(QRCodeUtils.GenQRCode(""));
    }
}
