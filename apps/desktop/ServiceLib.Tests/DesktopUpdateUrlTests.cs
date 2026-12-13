using Xunit;

namespace ServiceLib.Tests;
public class DesktopUpdateUrlTests
{
    [Theory]
    [InlineData("5.1.92")]
    [InlineData("5.1.91")]
    [InlineData("5.1.9")]
    [InlineData("5.0.0")]
    [InlineData("4.9.991")]
    public void DownloadTagHasVButPortableFilenameDoesNot(string version)
    {
        var core = CoreInfoManager.Instance.GetCoreInfo(ECoreType.v2rayN)!;
        var url64 = string.Format(core.DownloadUrlWin64!, version);
        var url32 = string.Format(core.DownloadUrlWin32!, version);
        Assert.Equal($"https://github.com/mcodersir/dicodePing/releases/download/v{version}/DicodePing-{version}-windows-x64-portable.zip", url64);
        Assert.Equal($"https://github.com/mcodersir/dicodePing/releases/download/v{version}/DicodePing-{version}-windows-x86-portable.zip", url32);
    }

    [Fact]
    public void PinnedCoreVersionsAndLegacyWin32UrlsMatch519()
    {
        var xray = CoreInfoManager.Instance.GetCoreInfo(ECoreType.Xray)!;
        Assert.Equal("26.12.8", xray.PinnedVersion);
        Assert.EndsWith("/download/v26.12.8/Xray-windows-32.zip", string.Format(xray.DownloadUrlWin32!, "v26.12.8"));

        var singbox = CoreInfoManager.Instance.GetCoreInfo(ECoreType.sing_box)!;
        Assert.Equal("1.14.9", singbox.PinnedVersion);
        Assert.EndsWith("/download/v1.14.9/sing-box-1.14.9-windows-386-legacy-windows-7.zip",
            string.Format(singbox.DownloadUrlWin32!, "v1.14.9", "1.14.9"));

        var usque = CoreInfoManager.Instance.GetCoreInfo(ECoreType.usque)!;
        Assert.Equal("4.2.1", usque.PinnedVersion);
        Assert.Equal("https://github.com/Diniboy1123/usque/releases/download/v4.2.1/usque_4.2.1_windows_386.zip",
            string.Format(usque.DownloadUrlWin32!, "v4.2.1", "4.2.1"));

        var aether = CoreInfoManager.Instance.GetCoreInfo(ECoreType.aether)!;
        Assert.Equal("2.5.0", aether.PinnedVersion);
        Assert.Equal("--version", aether.VersionArg);
        Assert.Equal("https://github.com/CluvexStudio/Aether/releases/download/v2.5.0/aether-windows-x86_64.zip",
            string.Format(aether.DownloadUrlWin64!, "v2.5.0"));
    }
}
