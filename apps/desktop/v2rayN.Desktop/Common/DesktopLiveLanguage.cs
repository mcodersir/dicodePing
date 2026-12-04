using Avalonia.Controls.Templates;
using Avalonia.Layout;
using v2rayN.Desktop.Views;

namespace v2rayN.Desktop.Common;

internal static class DesktopLiveLanguage
{
    // Static ResUI call sites outside the host and chooser retain their current
    // value until that view is reopened. Never rebuild a live VPN window.
    private static readonly string[] HostKeys =
    [
        "DicodeAbout",
        "DicodeAboutText",
        "DicodeAboutTitle",
        "DicodeAppSubtitle",
        "DicodeBestConnect",
        "DicodeCheckUpdates",
        "DicodeDomainFilter",
        "DicodeDownloadLabel",
        "DicodeEntryTitle",
        "DicodeFoxTitle",
        "DicodeHome",
        "DicodeHomeHint",
        "DicodeHomeSubtitle",
        "DicodeHomeTitle",
        "DicodeInterfaceStyle",
        "DicodeJoinTelegram",
        "DicodePreparationHint",
        "DicodePreparing",
        "DicodeProfiles",
        "DicodeProxies",
        "DicodeProxiesSubtitle",
        "DicodeProxiesTitle",
        "DicodeQuickConnect",
        "DicodeRefresh",
        "DicodeReports",
        "DicodeReportsSubtitle",
        "DicodeReportsTitle",
        "DicodeRoute",
        "DicodeServerPool",
        "DicodeSettings",
        "DicodeSettingsTabSanctions",
        "DicodeSettingsTitle",
        "DicodeSkipPreparation",
        "DicodeSmartConnect",
        "DicodeStopDiagnostics",
        "DicodeTraffic",
        "DicodeUploadLabel",
        "TbSettingsFontSize",
        "TbSettingsLanguage",
        "TbSettingsSetUWP",
        "TbSettingsTheme",
        "menuAddAnytlsServer",
        "menuAddCustomOutboundServer",
        "menuAddCustomServer",
        "menuAddHttpServer",
        "menuAddHysteria2Server",
        "menuAddNaiveServer",
        "menuAddPolicyGroupServer",
        "menuAddProxyChainServer",
        "menuAddServerViaClipboard",
        "menuAddServerViaImage",
        "menuAddServerViaScan",
        "menuAddShadowsocksServer",
        "menuAddSocksServer",
        "menuAddTrojanServer",
        "menuAddTuicServer",
        "menuAddVlessServer",
        "menuAddVmessServer",
        "menuAddWireguardServer",
        "menuBackupAndRestore",
        "menuClearServerStatistics",
        "menuDNSSetting",
        "menuExit",
        "menuFullConfigTemplate",
        "menuGlobalHotkeySetting",
        "menuNewUpdate",
        "menuOpenTheFileLocation",
        "menuOptionSetting",
        "menuRebootAsAdmin",
        "menuRegionalPresets",
        "menuRegionalPresetsDefault",
        "menuRegionalPresetsIran",
        "menuRegionalPresetsRussia",
        "menuReload",
        "menuRoutingSetting",
        "menuServers",
        "menuSetting",
        "menuSubUpdate",
        "menuSubscription",
    ];

    internal sealed record Choice(string Key, string Name, string? FlagCode);

    internal static IReadOnlyList<Choice> Choices() =>
        Global.LanguageOptions.Select(x => new Choice(x.Value, x.Display, FlagCode(x.Value))).ToArray();

    internal static string? FlagCode(string code) => code switch
    {
        "zh-Hans" => "CN", "zh-Hant" => "TW", "en" => "GB", "tr" => "TR",
        "bqi-IR" or "fa" => "IR", "ps" => "AF", "ja" => "JP", "fr" => "FR", "ru" => "RU",
        "hu" => "HU", "id" => "ID", "az" => "AZ", _ => null,
    };

    internal static readonly IDataTemplate ChoiceTemplate = new FuncDataTemplate<Choice>((choice, _) =>
    {
        if (choice is null) return new Border();
        Control marker = choice.FlagCode is { } flag
            ? new CountryFlagIcon { SourceText = flag, Width = 19, Height = 13, VerticalAlignment = VerticalAlignment.Center }
            : new PathIcon { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
                Data = Geometry.Parse("M12,3 A9,9 0 1,0 12,21 A9,9 0 1,0 12,3 Z M3,12 H21 M12,3 C8.4,6.8 8.4,17.2 12,21 C15.6,17.2 15.6,6.8 12,3 Z") };
        var name = new TextBlock { Text = choice.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var code = new TextBlock { Text = choice.Key, FlowDirection = FlowDirection.LeftToRight,
            FontSize = 10, Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(code, 2);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 5, Children = { marker, name, code } };
    });

    internal static void Apply(string code)
    {
        if (!Global.Languages.Contains(code)) return;
        var culture = CultureInfo.GetCultureInfo(code);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        ResUI.Culture = culture;
        UpdateCaptions(culture);
    }

    internal static void UpdateCaptions(CultureInfo culture)
    {
        if (Application.Current is not { } app) return;
        foreach (var key in HostKeys)
            app.Resources["DicodeLoc." + key] = ResUI.ResourceManager.GetString(key, culture) ?? key;
        app.Resources["DicodeLoc.FlowDirection"] = culture.TextInfo.IsRightToLeft
            || culture.TwoLetterISOLanguageName is "ar" or "fa" or "ps" or "bqi" or "ckb"
            ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }
}
