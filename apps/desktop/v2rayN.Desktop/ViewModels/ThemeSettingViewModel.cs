using Avalonia.Controls.Notifications;
using Avalonia.Controls.Primitives;
using AvaloniaEdit;
using v2rayN.Desktop.Common;
using Semi.Avalonia;

namespace v2rayN.Desktop.ViewModels;

public partial class ThemeSettingViewModel : MyReactiveObject
{
    [Reactive] public partial string CurrentTheme { get; set; }

    [Reactive] public partial int CurrentFontSize { get; set; }

    [Reactive] public partial string CurrentLanguage { get; set; }

    public ThemeSettingViewModel()
    {
        _config = AppManager.Instance.Config;

        BindingUI();
        RestoreUI();
    }

    private void RestoreUI()
    {
        ModifyTheme();
        ModifyFontFamily();
        ModifyFontSize();
    }

    private void BindingUI()
    {
        CurrentTheme = ReadScene();
        CurrentFontSize = _config.UiItem.CurrentFontSize;
        CurrentLanguage = _config.UiItem.CurrentLanguage;

        this.WhenAnyValue(x => x.CurrentTheme)
            .Subscribe(c =>
            {
                if (_config.UiItem.CurrentTheme != CurrentTheme)
                {
                    _config.UiItem.CurrentTheme = CurrentTheme;
                    ModifyTheme();
                    _ = ConfigHandler.SaveConfig(_config);
                }
            });

        this.WhenAnyValue(
                x => x.CurrentFontSize,
                y => y > 0)
            .Subscribe(c =>
            {
                if (_config.UiItem.CurrentFontSize != CurrentFontSize && CurrentFontSize >= Global.MinFontSize)
                {
                    _config.UiItem.CurrentFontSize = CurrentFontSize;
                    ModifyFontSize();
                    _ = ConfigHandler.SaveConfig(_config);
                }
            });

        this.WhenAnyValue(
                x => x.CurrentLanguage,
                y => y != null && !y.IsNullOrEmpty())
            .Subscribe(c =>
            {
                if (CurrentLanguage.IsNotEmpty() && _config.UiItem.CurrentLanguage != CurrentLanguage)
                {
                    _config.UiItem.CurrentLanguage = CurrentLanguage;
                    Thread.CurrentThread.CurrentUICulture = new(CurrentLanguage);
                    _ = ConfigHandler.SaveConfig(_config);
                    NoticeManager.Instance.Enqueue(ResUI.NeedRebootTips);
                }
            });
    }

    private void ModifyTheme() => ApplyScene(CurrentTheme);

    internal static string ReadScene() =>
        Enum.TryParse<ETheme>(AppManager.Instance.Config.UiItem.CurrentTheme, true, out var scene) && Enum.IsDefined(scene)
            ? scene.ToString() : nameof(ETheme.FollowSystem);

    private static readonly SemaphoreSlim SceneSaveGate = new(1, 1);

    internal static async Task SetSceneAsync(string scene)
    {
        await SceneSaveGate.WaitAsync();
        try
        {
            var config = AppManager.Instance.Config;
            if (scene == ReadScene()) return;
            var previous = config.UiItem.CurrentTheme;
            config.UiItem.CurrentTheme = scene;
            config.UiItem.AppearanceStyle = "glass";
            ApplyScene(scene);
            if (await ConfigHandler.SaveConfig(config) != 0)
            {
                config.UiItem.CurrentTheme = previous;
                ApplyScene(ReadScene());
                NoticeManager.Instance.Enqueue(ResUI.DicodeAppearanceSaveFailed, NoticeSeverity.Error);
            }
        }
        finally { SceneSaveGate.Release(); }
    }

    private static void ApplyScene(string currentTheme)
    {
        var app = Application.Current;
        if (app is not null)
        {
            var requestedVariant = currentTheme switch
            {
                nameof(ETheme.Dark) => ThemeVariant.Dark,
                nameof(ETheme.Light) => ThemeVariant.Light,
                nameof(ETheme.Aquatic) => SemiTheme.Aquatic,
                nameof(ETheme.Desert) => SemiTheme.Desert,
                nameof(ETheme.Dusk) => SemiTheme.Dusk,
                nameof(ETheme.NightSky) => SemiTheme.NightSky,
                _ => ThemeVariant.Default,
            };

            // Semi custom variants and Avalonia built-in variants do not share the
            // same resource ancestry. Apply both the variant and one explicit palette
            // so a live switch can never mix light surfaces with dark foregrounds.
            app.RequestedThemeVariant = requestedVariant;
            if (app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                foreach (var window in desktop.Windows)
                {
                    window.RequestedThemeVariant = requestedVariant;
                }
            }

            ApplyDicodePalette(app, currentTheme, app.ActualThemeVariant == ThemeVariant.Dark);
            Dispatcher.UIThread.Post(
                () => ApplyDicodePalette(app, currentTheme, app.ActualThemeVariant == ThemeVariant.Dark),
                DispatcherPriority.Render);
        }
    }

    internal static void RefreshAppearance()
    {
        if (Application.Current is { } app)
            ApplyDicodePalette(app, ReadScene(),
                app.ActualThemeVariant == ThemeVariant.Dark);
    }

    private static void ApplyDicodePalette(Application app, string themeName, bool systemIsDark)
    {
        var dark = themeName switch
        {
            nameof(ETheme.Light) or nameof(ETheme.Desert) => false,
            nameof(ETheme.FollowSystem) => systemIsDark,
            _ => true,
        };
        var palette = themeName switch
        {
            nameof(ETheme.Aquatic) => ("#172C31", "#1D373D", "#29454D", "#53747F", "#F0FAFC", "#BCD9DD", "#375A63", "#B6E2E9"),
            nameof(ETheme.Desert) => ("#EFE6D9", "#FDF7EE", "#F5E9D7", "#A88D6D", "#292019", "#5C4A39", "#EDDBC4", "#745129"),
            nameof(ETheme.Dusk) => ("#2A2433", "#332A3D", "#41354D", "#715D80", "#FAF4FE", "#D5C2DE", "#554564", "#DCC8E9"),
            nameof(ETheme.NightSky) => ("#192335", "#202C42", "#2B3A55", "#556A8C", "#F2F7FF", "#BECDE6", "#3B4D6C", "#C2D7FF"),
            _ when dark => ("#242424", "#2B2B2B", "#373737", "#595959", "#F1F1F1", "#C4C4C4", "#454545", "#B8B8B8"),
            _ => ("#E4E4E4", "#F6F6F6", "#EBEBEB", "#ABABAB", "#181818", "#474747", "#D9D9D9", "#565656"),
        };
        var neutral = themeName is not (nameof(ETheme.Aquatic) or nameof(ETheme.Desert) or nameof(ETheme.Dusk) or nameof(ETheme.NightSky));
        static string Tint(string solid, string opacity) => "#" + opacity + solid[1..];

        SetBrush(app, "DicodePageBackground", palette.Item1);
        SetBrush(app, "DicodeSurface", palette.Item2);
        SetBrush(app, "DicodeSurfaceElevated", palette.Item3);
        SetBrush(app, "DicodeBorder", palette.Item4);
        SetBrush(app, "DicodeTextPrimary", palette.Item5);
        SetBrush(app, "DicodeTextSecondary", palette.Item6);
        SetBrush(app, "DicodeSelection", palette.Item7);
        SetBrush(app, "DicodeAccent", palette.Item8);
        SetBrush(app, "DicodeAccentOutline", neutral ? (dark ? "#858585" : "#767676") : palette.Item8);
        SetBrush(app, "DicodeMenuSurface", palette.Item3);
        SetBrush(app, "DicodeSelectionSurface", palette.Item2);
        SetBrush(app, "DicodeSwitchTrack", palette.Item4);
        SetBrush(app, "DicodeSwitchActive", palette.Item8);
        SetBrush(app, "DicodeActionBackground", palette.Item5);
        SetBrush(app, "DicodeActionForeground", palette.Item1);
        app.Resources["DicodeSurfaceRadius"] = new CornerRadius(22);
        app.Resources["DicodeGlassEnabled"] = true;
        app.Resources["DicodeClassicEnabled"] = false;
        SetBrush(app, "DicodeWindowTint", neutral ? (dark ? "#8F242424" : "#96EEEEEE") : Tint(palette.Item1, "96"));
        SetBrush(app, "DicodeConnectedStatus", dark ? "#91DEBC" : "#146545");
        SetBrush(app, "DicodeNoticeInfo", dark ? "#AFCFFF" : "#174B91");
        SetBrush(app, "DicodeNoticeWarning", dark ? "#FFDC8C" : "#745101");
        SetBrush(app, "DicodeNoticeError", dark ? "#FFB9BB" : "#982C32");

        SetBrush(app, "DicodeSkeletonFill", dark ? "#555555" : "#D0D0D0");
        SetBrush(app, "DicodeSkeletonEdge", dark ? "#858585" : "#A7A7A7");
        SetBrush(app, "DicodeSurfaceFinish", neutral ? (dark ? "#903A3A3A" : "#A8FAFAFA") : Tint(palette.Item2, "B8"));
        SetBrush(app, "DicodeSurfaceEdge", neutral ? (dark ? "#91777777" : "#76858585") : Tint(palette.Item4, "BB"));
        app.Resources["DicodeSurfaceShadow"] = BoxShadows.Parse(dark ? "0 6 22 0 #40000000" : "0 6 20 0 #24000000");

        SetBrush(app, "DicodeActionBackground", dark ? "#B7B7B7" : "#4D4D4D");
        SetBrush(app, "DicodeActionForeground", dark ? "#1A1A1A" : "#F4F4F4");
        SetBrush(app, "DicodeMenuSurface", neutral ? (dark ? "#EC303030" : "#F2F1F1F1") : Tint(palette.Item3, "F2"));
        app.Resources["DicodeSelectionSurface"] = app.Resources["DicodeMenuSurface"];
        SetBrush(app, "DicodeSwitchTrack", dark ? "#424242" : "#DADADA");
        SetBrush(app, "DicodeSwitchActive", dark ? "#BFBFBF" : "#515151");
        SetBrush(app, "DicodeControlOffKnob", dark ? "#C9C9C9" : "#5D5D5D");
        SetBrush(app, "DicodeControlCheckedGlyph", dark ? "#232323" : "#FAFAFA");
        SetBrush(app, "DicodeRadioCheckedDot", dark ? "#E3E3E3" : "#343434");
        var fa = (ResUI.Culture ?? System.Globalization.CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "fa";
        app.Resources["DicodeToggleOffLabel"] = fa ? "خاموش" : "Off";
        app.Resources["DicodeToggleOnLabel"] = fa ? "روشن" : "On";
    }

    private static void SetBrush(Application app, string key, string color) =>
        app.Resources[key] = new SolidColorBrush(Color.Parse(color));

    private void ModifyFontSize()
    {
        double size = CurrentFontSize;
        if (size < Global.MinFontSize)
        {
            return;
        }

        Style style = new(x => Selectors.Or(
            x.OfType<Button>(),
            x.OfType<TextBox>(),
            x.OfType<TextBlock>(),
            x.OfType<SelectableTextBlock>(),
            x.OfType<Menu>(),
            x.OfType<ContextMenu>(),
            x.OfType<DataGridRow>(),
            x.OfType<ListBoxItem>(),
            x.OfType<HeaderedContentControl>(),
            x.OfType<TextEditor>()
        ));
        style.Add(new Setter()
        {
            Property = TemplatedControl.FontSizeProperty,
            Value = size,
        });
        Application.Current?.Styles.Add(style);

        ModifyFontSizeEx(size);
    }

    private void ModifyFontSizeEx(double size)
    {
        //DataGrid
        var rowHeight = 20 + (size / 2);
        var style = new Style(x => x.OfType<DataGrid>());
        style.Add(new Setter(DataGrid.RowHeightProperty, rowHeight));
        Application.Current?.Styles.Add(style);
    }

    private void ModifyFontFamily()
    {
        var currentFontFamily = "avares://DicodePing/Assets/Fonts#Vazirmatn, avares://DicodePing/Assets/Fonts#Open Sans";

        try
        {
            Style style = new(x => Selectors.Or(
                x.OfType<Button>(),
                x.OfType<TextBox>(),
                x.OfType<TextBlock>(),
                x.OfType<SelectableTextBlock>(),
                x.OfType<Menu>(),
                x.OfType<ContextMenu>(),
                x.OfType<DataGridRow>(),
                x.OfType<ListBoxItem>(),
                x.OfType<HeaderedContentControl>(),
                x.OfType<WindowNotificationManager>(),
                x.OfType<TextEditor>()
            ));
            style.Add(new Setter()
            {
                Property = TemplatedControl.FontFamilyProperty,
                Value = new FontFamily(currentFontFamily),
            });
            Application.Current?.Styles.Add(style);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("ModifyFontFamily", ex);
        }
    }
}
