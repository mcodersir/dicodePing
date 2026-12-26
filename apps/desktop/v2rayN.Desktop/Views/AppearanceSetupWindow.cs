using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using ServiceLib.Services;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.ViewModels;

namespace v2rayN.Desktop.Views;

public sealed class AppearanceSetupWindow : Window
{
    private const string SetupVersion = "5.1.4";
    public static string MarkerPath => Utils.GetConfigPath("appearance-setup-514.done");

    public static bool NeedsSetup(string markerPath) => !File.Exists(markerPath);

    private sealed record LanguageChoice(string Value, string NativeName, string Country)
    {
        public string Code => Value.ToUpperInvariant();
        public override string ToString() => $"{NativeName} ({Code})";
    }

    private static readonly Dictionary<string, string> LanguageFlags = new()
    {
        ["zh-Hans"] = "CN", ["zh-Hant"] = "TW", ["en"] = "GB", ["ar"] = "SA",
        ["tr"] = "TR", ["bqi-IR"] = "IR", ["ps"] = "AF", ["ja"] = "JP", ["fa"] = "IR",
        ["fr"] = "FR", ["ru"] = "RU", ["hu"] = "HU", ["id"] = "ID", ["az"] = "AZ",
    };

    public AppearanceSetupWindow(Action completed)
    {
        Width = 516;
        Height = 554;
        MinWidth = 320;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var config = AppManager.Instance.Config;
        var choices = Global.LanguageOptions.Select(option => new LanguageChoice(
            option.Value, option.Display, LanguageFlags.GetValueOrDefault(option.Value, ""))).ToArray();
        var culture = SafeCulture(choices.FirstOrDefault(x => x.Value == config.UiItem.CurrentLanguage)?.Value ?? "en");
        var selectedScene = ThemeSettingViewModel.ReadScene();
        var step = 1;
        var saving = false;

        var language = new ComboBox
        {
            Name = "SetupLanguage",
            ItemsSource = choices,
            SelectedItem = choices.First(option => option.Value == culture.Name),
            MaxDropDownHeight = 256,
            ItemTemplate = new FuncDataTemplate<LanguageChoice>((option, _) => option is null ? null : new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children =
                {
                    new CountryFlagIcon { SourceText = option.Country, Width = 21, Height = 14, VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = option.NativeName, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 148 },
                    new TextBlock { Text = option.Code, FontSize = 11, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Center },
                },
            }),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MinHeight = 40,
        };
        var scene = new ComboBox { Name = "SetupGlassScene", HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 40, MaxDropDownHeight = 256 };
        var moduleBaseline = config.GuiItem.ReadModulePreferences();
        var adBlock = ModuleChoice("SetupBlockAds", moduleBaseline.Values.Advertising);
        var trackers = ModuleChoice("SetupBlockTrackers", moduleBaseline.Values.Tracking);
        var routeCheck = ModuleChoice("SetupRouteCheck", moduleBaseline.Values.RouteCheck);
        var udp443 = ModuleChoice("SetupBlockUdp443", moduleBaseline.Values.Udp443);
        var progress = Label("", 13);
        var heading = Label("", 23, FontWeight.SemiBold);
        var detail = Label("", 14);
        var error = Label("", 13);
        error.IsVisible = false;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        var body = new StackPanel { Spacing = 4, Margin = new Thickness(16, 4) };
        var scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = body };
        var back = new Button { Name = "SetupBack", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        var next = new Button { Name = "CompleteAppearanceSetup", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetAutomationId(next, "CompleteAppearanceSetup");
        var skip = new Button { Name = "SetupSkipModules", MinHeight = 40, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        var buttons = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,*,8,*"), Children = { back, skip, next } };
        Grid.SetColumn(skip, 2);
        Grid.SetColumn(next, 4);
        var footer = new StackPanel { Margin = new Thickness(16, 4, 16, 10), Spacing = 4, Children = { error, buttons } };
        Grid.SetRow(footer, 1);
        var panel = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { scroll, footer } };
        var shell = new Border { Margin = new Thickness(8), CornerRadius = new CornerRadius(18), Child = panel };
        shell.Classes.Add("DicodeCard");
        Content = shell;

        string L(string fa, string en, string ar) => culture.TwoLetterISOLanguageName switch { "fa" => fa, "ar" => ar, _ => en };

        void RenderStep()
        {
            FlowDirection = culture.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Title = L("آشنایی با دیکد پینگ", "Welcome to DicodePing", "مرحبًا بك في DicodePing");
            progress.Text = step == 1
                ? L("مرحلهٔ ۱ از ۲", "Step 1 of 2", "الخطوة ١ من ٢")
                : L("مرحلهٔ ۲ از ۲", "Step 2 of 2", "الخطوة ٢ من ٢");
            heading.Text = step == 1
                ? L("زبان و ظاهر", "Language and appearance", "اللغة والمظهر")
                : L("ابزارهای اتصال", "Connection tools", "أدوات الاتصال");
            detail.Text = step == 1
                ? L("این گزینه‌ها بعداً از تنظیمات قابل تغییرند.", "You can change both later in Settings.", "يمكنك تغيير الخيارين لاحقًا من الإعدادات.")
                : L("انتخاب‌ها اختیاری‌اند و ممکن است از اتصال بعدی اثر کنند. اتصال فعلی قطع نمی‌شود.", "These choices are optional and may take effect on your next connection. The current connection will not be restarted.", "هذه الخيارات اختيارية وقد تُطبّق عند الاتصال التالي. لن يُعاد تشغيل الاتصال الحالي.");
            back.Content = L("بازگشت", "Back", "رجوع");
            skip.Content = L("رد کردن", "Skip", "تخطّ");
            next.Content = step == 1 ? L("ادامه", "Continue", "متابعة") : L("اعمال", "Apply", "تطبيق");
            back.IsVisible = skip.IsVisible = step == 2;
            Grid.SetColumn(next, step == 1 ? 0 : 4);
            Grid.SetColumnSpan(next, step == 1 ? 5 : 1);
            error.IsVisible = false;
            body.Children.Clear();
            body.Children.Add(progress);
            body.Children.Add(heading);
            body.Children.Add(detail);
            if (step == 1)
            {
                var oldCulture = ResUI.Culture;
                try
                {
                    ResUI.Culture = culture;
                    GlassAppearance.UseScenes(scene);
                }
                finally { ResUI.Culture = oldCulture; }
                scene.SelectedValue = selectedScene;
                AddField(L("زبان برنامه", "App language", "لغة التطبيق"), language);
                AddField(L("سبک شیشهٔ مایع", "Liquid Glass style", "نمط الزجاج السائل"), scene);
            }
            else
            {
                AddModule(L("مسدودسازی تبلیغات", "Block advertising domains", "حجب نطاقات الإعلانات"),
                    L("در مسیرهای سازگار، چند دامنهٔ تبلیغاتی را ببندید. تبلیغات داخل ویدیو را تضمینی حذف نمی‌کند.", "Block selected ad domains on compatible routes. This does not guarantee in-video ad removal.", "احجب نطاقات إعلانية محددة على المسارات المتوافقة. لا يضمن هذا إزالة إعلانات الفيديو."), adBlock);
                AddModule(L("مسدودسازی ردیاب‌ها", "Block selected trackers", "حجب متتبعات محددة"),
                    L("برای نمونه، چند دامنهٔ تحلیلی شناخته‌شده را در مسیرهای سازگار ببندید.", "For example, block selected analytics domains on compatible routes.", "مثلًا، احجب بعض نطاقات التحليلات على المسارات المتوافقة."), trackers);
                AddModule(L("بررسی خودکار مسیر", "Automatic route check", "فحص المسار تلقائيًا"),
                    L("پس از اتصال تأخیر مسیر را بسنجید؛ این عدد سرعت یک سایت خاص نیست.", "Measure route delay after connecting. This is not a per-site speed test.", "قس تأخير المسار بعد الاتصال. لا يقيس ذلك سرعة موقع بعينه."), routeCheck);
                AddModule(L("مسدودسازی UDP روی پورت ۴۴۳", "Block UDP on port 443", "حجب UDP على المنفذ ٤٤٣"),
                    L("برای عیب‌یابی HTTP/3 در مسیرهای سازگار. ممکن است روی برنامه‌های وابسته به این پورت اثر بگذارد.", "Troubleshoot HTTP/3 on compatible routes. Apps that need this port may be affected.", "استكشف أعطال HTTP/3 على المسارات المتوافقة. قد تتأثر التطبيقات التي تعتمد على هذا المنفذ."), udp443);
                AddModule(L("آزمایش موقعیت GPS", "GPS location lab", "مختبر موقع GPS"),
                    L("در ماژول‌ها، مختصات یک شهر را در صفحهٔ آزمایش داخلی امتحان کنید. GPS سیستم یا IP شما تغییر نمی‌کند.", "In Modules, try a city’s coordinates in the built-in test page. This does not change system GPS or your IP.", "من الوحدات، جرّب إحداثيات مدينة في صفحة الاختبار الداخلية. لا يغيّر ذلك GPS النظام أو عنوان IP."));
            }
            scroll.Offset = default;
        }

        void AddField(string title, ComboBox control)
        {
            AutomationProperties.SetName(control, title);
            body.Children.Add(Label(title, 14, FontWeight.SemiBold));
            body.Children.Add(control);
        }

        void AddModule(string title, string example, CheckBox? choice = null)
        {
            var content = new StackPanel { Spacing = 4 };
            if (choice is not null)
            {
                choice.Content = Label(title, 14, FontWeight.SemiBold);
                AutomationProperties.SetName(choice, title);
                content.Children.Add(choice);
            }
            else content.Children.Add(Label(title, 14, FontWeight.SemiBold));
            content.Children.Add(Label(example, 13));
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(11),
                Child = content,
            };
            card.Classes.Add("DicodeCard");
            body.Children.Add(card);
        }

        void SetStep(int value)
        {
            if (scene.SelectedValue is string current) selectedScene = current;
            step = value;
            RenderStep();
            (step == 1 ? language as Control : back).Focus();
        }

        language.SelectionChanged += (_, _) =>
        {
            if (step != 1 || language.SelectedItem is not LanguageChoice selected || culture.Name == selected.Value) return;
            culture = SafeCulture(selected.Value);
            if (scene.SelectedValue is string current) selectedScene = current;
            Dispatcher.UIThread.Post(() =>
            {
                if (step != 1 || !IsVisible) return;
                RenderStep();
                language.Focus();
            });
        };
        back.Click += (_, _) => { if (!saving) SetStep(1); };
        next.Click += async (_, _) =>
        {
            if (saving) return;
            if (step == 1) SetStep(2);
            else await Finish(true);
        };
        skip.Click += async (_, _) => { if (!saving && step == 2) await Finish(false); };

        async Task Finish(bool applyModules)
        {
            saving = true;
            back.IsEnabled = next.IsEnabled = skip.IsEnabled = false;
            var oldLanguage = config.UiItem.CurrentLanguage;
            var oldScene = config.UiItem.CurrentTheme;
            var proposed = new DesktopSmartEnginePreferences(
                adBlock.IsChecked == true, trackers.IsChecked == true, routeCheck.IsChecked == true, udp443.IsChecked == true);
            var changedModules = applyModules && moduleBaseline.Values != proposed;
            var saved = false;
            try
            {
                if (oldLanguage != culture.Name || !string.Equals(oldScene, selectedScene, StringComparison.OrdinalIgnoreCase) ||
                    changedModules)
                {
                    config.UiItem.CurrentLanguage = culture.Name;
                    config.UiItem.CurrentTheme = selectedScene;
                    var persisted = changedModules
                        ? await ConfigHandler.SaveDesktopModulePreferences(config, moduleBaseline, proposed)
                        : await ConfigHandler.SaveConfig(config) == 0;
                    if (!persisted)
                        throw new IOException("Unable to persist onboarding choices.");
                }
                saved = true;
                moduleBaseline = config.GuiItem.ReadModulePreferences();
                await WriteCompletionMarker(MarkerPath);
            }
            catch (Exception ex)
            {
                if (!saved) { config.UiItem.CurrentLanguage = oldLanguage; config.UiItem.CurrentTheme = oldScene; }
                var newest = config.GuiItem.ReadModulePreferences();
                if (!saved && changedModules && !ReferenceEquals(moduleBaseline, newest))
                {
                    moduleBaseline = newest;
                    adBlock.IsChecked = newest.Values.Advertising;
                    trackers.IsChecked = newest.Values.Tracking;
                    routeCheck.IsChecked = newest.Values.RouteCheck;
                    udp443.IsChecked = newest.Values.Udp443;
                    error.Text = L("تنظیمات ماژول تغییر کرده است. گزینه‌ها را دوباره انتخاب کنید.",
                        "Module preferences changed. Review your choices again.",
                        "تغيّرت تفضيلات الوحدات. راجع اختياراتك مجددًا.");
                }
                else
                {
                    error.Text = L("ذخیره انجام نشد. دوباره امتحان کنید.", "Could not save your choices. Try again.", "تعذّر حفظ اختياراتك. حاول مجددًا.");
                }
                error.IsVisible = true;
                Logging.SaveLog("Appearance setup", ex);
                saving = false;
                back.IsEnabled = next.IsEnabled = skip.IsEnabled = true;
                return;
            }
            CultureInfo.DefaultThreadCurrentUICulture = culture;
            CultureInfo.CurrentUICulture = culture;
            ResUI.Culture = culture;
            ThemeSettingViewModel.RefreshAppearance();
            completed();
            Close();
        }
        Closing += (_, args) => { if (saving && NeedsSetup(MarkerPath)) args.Cancel = true; };
        Opened += (_, _) => language.Focus();
        RenderStep();
    }

    private static CheckBox ModuleChoice(string name, bool enabled) =>
        new() { Name = name, IsChecked = enabled, MinHeight = 32 };

    private static TextBlock Label(string text, double size, FontWeight? weight = null) =>
        new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeight.Normal, TextWrapping = TextWrapping.Wrap };

    private static CultureInfo SafeCulture(string language)
    {
        try { return CultureInfo.GetCultureInfo(language); }
        catch (CultureNotFoundException) { return CultureInfo.GetCultureInfo("en"); }
    }

    private static async Task WriteCompletionMarker(string path)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, SetupVersion);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
