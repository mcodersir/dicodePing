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
        CurrentTheme = Enum.TryParse<ETheme>(_config.UiItem.CurrentTheme, true, out var savedTheme)
            ? savedTheme.ToString()
            : nameof(ETheme.FollowSystem);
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

    private void ModifyTheme()
    {
        var app = Application.Current;
        if (app is not null)
        {
            var requestedVariant = CurrentTheme switch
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

            ApplyDicodePalette(app, CurrentTheme, app.ActualThemeVariant == ThemeVariant.Dark);
            Dispatcher.UIThread.Post(
                () => ApplyDicodePalette(app, CurrentTheme, app.ActualThemeVariant == ThemeVariant.Dark),
                DispatcherPriority.Render);
        }
    }

    internal static void RefreshAppearance()
    {
        if (Application.Current is { } app)
            ApplyDicodePalette(app, AppManager.Instance.Config.UiItem.CurrentTheme ?? nameof(ETheme.FollowSystem),
                app.ActualThemeVariant == ThemeVariant.Dark);
    }

    private static void ApplyDicodePalette(Application app, string themeName, bool systemIsDark)
    {
        var glass = GlassAppearance.IsEnabled;
        var dark = themeName switch
        {
            nameof(ETheme.Light) or nameof(ETheme.Desert) => false,
            nameof(ETheme.FollowSystem) => systemIsDark,
            _ => true,
        };
        var palette = glass ? (dark
            ? ("#242424", "#2B2B2B", "#373737", "#595959", "#F1F1F1", "#C4C4C4", "#454545", "#B8B8B8")
            : ("#E4E4E4", "#F6F6F6", "#EBEBEB", "#ABABAB", "#181818", "#474747", "#D9D9D9", "#565656"))
            : themeName switch
        {
            nameof(ETheme.Dark) => ("#101010", "#171717", "#202020", "#363636", "#F5F5F4", "#AEAEAA", "#30302C", "#F5BC63"),
            nameof(ETheme.Aquatic) => ("#071B20", "#0C252B", "#123139", "#24505A", "#EAFBFC", "#A9D0D4", "#164957", "#48C6D4"),
            nameof(ETheme.Desert) => ("#FBF5E9", "#FFFDF8", "#F5EBD9", "#E2D2B8", "#2B241B", "#746653", "#F2DFC0", "#B8762D"),
            nameof(ETheme.Dusk) => ("#1B1422", "#241A2D", "#30213B", "#503B5E", "#FAF3FF", "#C8B3D2", "#49305D", "#C58AE2"),
            nameof(ETheme.NightSky) => ("#080F20", "#0E1930", "#15233E", "#293D60", "#F2F6FF", "#AAB9D3", "#183A66", "#72A8FF"),
            nameof(ETheme.FollowSystem) when systemIsDark => ("#101010", "#171717", "#202020", "#363636", "#F5F5F4", "#AEAEAA", "#30302C", "#F5BC63"),
            _ => ("#F6F7FB", "#FFFFFF", "#F0F2F8", "#E0E4EE", "#222535", "#70758A", "#EAECFF", "#6465D8"),
        };

        SetBrush(app, "DicodePageBackground", palette.Item1);
        SetBrush(app, "DicodeSurface", palette.Item2);
        SetBrush(app, "DicodeSurfaceElevated", palette.Item3);
        SetBrush(app, "DicodeBorder", palette.Item4);
        SetBrush(app, "DicodeTextPrimary", palette.Item5);
        SetBrush(app, "DicodeTextSecondary", palette.Item6);
        SetBrush(app, "DicodeSelection", palette.Item7);
        SetBrush(app, "DicodeAccent", palette.Item8);
        SetBrush(app, "DicodeAccentOutline", glass ? (dark ? "#858585" : "#767676") : palette.Item8);
        SetBrush(app, "DicodeMenuSurface", palette.Item3);
        SetBrush(app, "DicodeSelectionSurface", palette.Item2);
        SetBrush(app, "DicodeSwitchTrack", palette.Item4);
        SetBrush(app, "DicodeSwitchActive", palette.Item8);
        SetBrush(app, "DicodeActionBackground", palette.Item5);
        SetBrush(app, "DicodeActionForeground", palette.Item1);
        app.Resources["DicodeSurfaceRadius"] = new CornerRadius(glass ? 22 : 14);
        app.Resources["DicodeGlassEnabled"] = glass;
        app.Resources["DicodeClassicEnabled"] = !glass;
        SetBrush(app, "DicodeWindowTint", dark ? "#8F242424" : "#96EEEEEE");
        SetBrush(app, "DicodeConnectedStatus", dark ? "#91DEBC" : "#146545");
        SetBrush(app, "DicodeSkeletonFill", dark ? "#555555" : "#D0D0D0");
        SetBrush(app, "DicodeSkeletonEdge", dark ? "#858585" : "#A7A7A7");
        SetBrush(app, "DicodeSurfaceFinish", glass ? (dark ? "#903A3A3A" : "#A8FAFAFA") : palette.Item2);
        SetBrush(app, "DicodeSurfaceEdge", glass ? (dark ? "#91777777" : "#76858585") : palette.Item4);
        app.Resources["DicodeSurfaceShadow"] = glass
            ? BoxShadows.Parse(dark ? "0 6 22 0 #40000000" : "0 6 20 0 #24000000")
            : default(BoxShadows);
        if (!glass)
            return;

        SetBrush(app, "DicodeActionBackground", dark ? "#B7B7B7" : "#4D4D4D");
        SetBrush(app, "DicodeActionForeground", dark ? "#1A1A1A" : "#F4F4F4");
        SetBrush(app, "DicodeMenuSurface", dark ? "#EC303030" : "#F2F1F1F1");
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
