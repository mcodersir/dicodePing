using Xunit;

namespace ServiceLib.Tests;

public class StartupConfigRecoveryTests
{
    [Theory]
    [InlineData("{broken JSON")]
    [InlineData("null")]
    [InlineData("")]
    public void ExistingUnreadableConfigurationNeverBecomesFreshDefaults(string content)
    {
        WithIsolatedConfig(content, path =>
        {
            var before = File.ReadAllBytes(path);
            Assert.Null(ConfigHandler.LoadConfig());
            Assert.Equal(before, File.ReadAllBytes(path));
        });
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"invalid culture !\"")]
    [InlineData("\"en\"")]
    public void PartialLegacySettingsRestoreRequiredListenerWithoutResettingSelection(string language)
    {
        var content = $$$"""
            {"IndexId":"preserve-profile","SubIndexId":"preserve-subscription",
             "Inbound":[],"GuiItem":null,
             "UiItem":{"CurrentLanguage":{{{language}}},"PersianDefaultRevision":493},
             "TunModeItem":{"UseSystemProxyMode":true,"EnableTun":false,"Mtu":1400}}
            """;
        WithIsolatedConfig(content, path =>
        {
            var config = ConfigHandler.LoadConfig();
            Assert.NotNull(config);
            Assert.Equal("preserve-profile", config.IndexId);
            Assert.Equal("preserve-subscription", config.SubIndexId);
            Assert.Equal(nameof(EInboundProtocol.socks), Assert.Single(config.Inbound).Protocol);
            Assert.Equal(10808, config.Inbound[0].LocalPort);
            Assert.Equal(language == "\"en\"" ? "en" : "fa", config.UiItem.CurrentLanguage);
            Assert.True(config.TunModeItem.UseSystemProxyMode);
            Assert.False(config.TunModeItem.EnableTun);
            Assert.Equal(1400, config.TunModeItem.Mtu);
            Assert.Equal(content, File.ReadAllText(path));
        });
    }

    [Theory]
    [InlineData(true, "old-active", "new-selected", "old-active")]
    [InlineData(true, "new-selected", "new-selected", "new-selected")]
    [InlineData(false, null, "new-selected", "new-selected")]
    public void ProfileCardMarkerRepresentsActualConnectedRouteOrDisconnectedSelection(bool running, string? active, string selected, string expected)
    {
        Assert.Equal(expected, ServiceLib.ViewModels.ProfilesViewModel.DisplayProfileId(running, active, selected));
    }

    private static void WithIsolatedConfig(string content, Action<string> run)
    {
        var previous = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        var directory = Directory.CreateTempSubdirectory("dicode-startup-config-");
        try
        {
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", directory.FullName);
            var path = Utils.GetConfigPath(Global.ConfigFileName);
            File.WriteAllText(path, content);
            run(path);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", previous);
            directory.Delete(recursive: true);
        }
    }
}
