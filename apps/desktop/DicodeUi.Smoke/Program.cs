using ReactiveUI.Primitives;
using ReactiveUI.Avalonia;
using v2rayN.Desktop.Common;
using Avalonia.VisualTree;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using ServiceLib.Manager;
using ServiceLib.Models;
using ServiceLib.Models.Configs;
using ServiceLib.Models.Dto;
using ServiceLib.Enums;
using System.Reflection;
using v2rayN.Desktop.Views;

if (args.Length == 0)
{
    DesktopLayoutSuite.Run();
    return;
}

if (args.FirstOrDefault() == DicodeCommunityNativeSmoke.Mode)
{
    if (args.Length != 2) throw new ArgumentException("Expected path to the verified Xray v26.12.1 binary");
    DicodeCommunityNativeSmoke.Verify(args[1]).GetAwaiter().GetResult();
    return;
}

if (args.FirstOrDefault() == DicodeProbePersistenceSmoke.ChildMode)
{
    DicodeProbePersistenceSmoke.Run(args).GetAwaiter().GetResult();
    return;
}
if (args.Contains(DicodeProbePersistenceSmoke.ParentMode))
    DicodeProbePersistenceSmoke.Verify().GetAwaiter().GetResult();
if (args.Contains(DicodeProbePersistenceSmoke.ParentMode)) return;

// The privacy check owns the process-wide logger briefly. Run it before
// constructing windows that can start background jobs or apply log preferences.
if (args.Contains("--persistent-log-privacy"))
    DicodePackagingPrivacySmoke.VerifyPersistentLogPrivacy();
if (args.Contains("--persistent-log-privacy")) return;

AppBuilder.Configure<v2rayN.Desktop.App>().WithFontByDefault().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseReactiveUI(_ => { }).SetupWithoutStarting();
typeof(AppManager).GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic)!
    .SetValue(AppManager.Instance, new Config { UiItem = new UIItem(), MsgUIItem = new MsgUIItem { AutoRefresh = false } });
Directory.CreateDirectory("desktop-qa");
if (args.Contains("--desktop-onboarding-514"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-onboarding-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize onboarding fixture");
    VerifyOnboarding514();
    return;
}

if (args is ["--desktop-smart-preview"])
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-smart-preview-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize Smart Engine preview fixture");
    DesktopSmartEnginePreviewSmoke.Verify();
    return;
}

if (args.Contains("--desktop-module-recovery"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-module-recovery-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize recovery UI fixture");
    DesktopModuleRecoverySmoke.Verify();
    return;
}

if (args.Contains("--desktop-module-capabilities"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-modules-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize module UI fixture");
    DesktopModuleCapabilitySmoke.Verify();
    return;
}

if (args.Contains("--fox-vault"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-vault-ui-app-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize vault layout fixture");
    DicodePoolAndFoxSmoke.VerifyVaultRecovery();
    return;
}
if (args.Contains("--desktop-513"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-513-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize desktop 513 fixture");
    DicodeGlass513Smoke.VerifyScenes();
    DicodeGlass513Smoke.VerifySubscriptions();
    DicodeGlass513Smoke.VerifyScrollFade();
    DicodeGlass513Smoke.VerifyNotices();
    return;
}
if (args.Contains("--desktop-busy-cues"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-busy-ui-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize desktop loading fixture");
    DicodeLoadingSmoke.Verify();
    return;
}

if (args is not [DesktopLayoutSuite.LayoutMode, var group])
    throw new ArgumentException("Expected an existing smoke mode or --desktop-layout <group>.");

if (group.StartsWith("profiles-", StringComparison.Ordinal)
    && int.TryParse(group.AsSpan("profiles-".Length), out var viewportWidth)
    && DesktopLayoutSuite.ProfileWidths.Contains(viewportWidth))
{
    VerifyProfilesLayout(viewportWidth);
    return;
}

if (group == "controls")
{
    VerifyGlassIndicators();
    VerifyReports();
    return;
}

Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-layout-514-" + Guid.NewGuid()));
if (!AppManager.Instance.InitApp()) throw new Exception($"Could not initialize desktop layout fixture ({group})");

if (DesktopLayoutSuite.TryParsePool(group, out var poolWidth, out var poolRtl, out var poolDark))
{
    DicodePoolAndFoxSmoke.VerifyPoolLayout(poolWidth, poolRtl, poolDark);
    return;
}

switch (group)
{
    case "shell": VerifyHomeShell(); break;
    case "home": VerifyHomeMaterial(); break;
    case "options": VerifyOptionSettings(); break;
    case "caption": VerifyWindowCaption(); break;
    case "fox": VerifyFoxLayout(); break;
    case "settings-proxy": VerifySettingsAndProxies(); break;
    case "chooser": VerifyChooser(); break;
    case "fox-reopen": DicodePoolAndFoxSmoke.VerifyReopenedFox(); break;
    case "updater": VerifyUpdater(); break;
    case "ranking": VerifyRanking(); break;
    case "modules-main": VerifyMainModules(); break;
    case "packaging": DicodePackagingPrivacySmoke.Run(); break;
    default: throw new ArgumentException($"Unknown desktop layout group: {group}");
}

static void VerifyOnboarding514()
{
    var config = AppManager.Instance.Config;
    config.GuiItem ??= new GUIItem();
    var oldLanguage = config.UiItem.CurrentLanguage;
    var oldTheme = config.UiItem.CurrentTheme;
    foreach (var (size, locale) in new[] { (new Size(320,360), "fa"), (new Size(640,600), "en") })
    {
        config.UiItem.CurrentLanguage = locale;
        config.UiItem.CurrentTheme = "Dusk";
        var setup = new AppearanceSetupWindow(() => throw new Exception("Closing without completing must not launch main window"))
            { Width = size.Width, Height = size.Height };
        setup.Show(); setup.Measure(size); setup.Arrange(new Rect(size));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var pickers = setup.GetVisualDescendants().OfType<ComboBox>().ToList();
        if (pickers.Count != 2 || pickers[1].Items.Count != Enum.GetValues<ETheme>().Length ||
            !Equals(pickers[1].SelectedValue, "Dusk") || pickers.Any(c => string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(c))) ||
            setup.FlowDirection != (locale == "fa" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight))
            throw new Exception("Onboarding controls must preserve the configured scene, support every appearance style and be named/RTL");
        if (!setup.GetVisualDescendants().OfType<CountryFlagIcon>().Any(c => c.SourceText == (locale == "fa" ? "IR" : "GB")))
            throw new Exception("The selected language's bundled flag was not rendered");

        var complete = setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CompleteAppearanceSetup");
        ValidateButton(complete);
        var footerTop = complete.TranslatePoint(new Point(0, 0), setup)!.Value.Y;
        foreach (var picker in pickers)
        {
            var bottom = picker.TranslatePoint(new Point(0, picker.Bounds.Height), setup)!.Value.Y;
            if (bottom > footerTop - 8) throw new Exception($"Picker {picker.Name} was clipped under the sticky footer at {locale} {size}: {bottom} vs {footerTop}");
        }
        for (var i = 0; i < 10 && !complete.IsFocused; i++)
        {
            setup.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            setup.KeyRelease(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        if (!complete.IsFocused) throw new Exception("Continue was not reachable by keyboard");
        setup.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        setup.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        if (setup.GetVisualDescendants().OfType<ComboBox>().Any() ||
            !setup.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == (locale == "fa" ? "آزمایش موقعیت GPS" : "GPS location lab")))
            throw new Exception("Keyboard continuation did not show the actual Modules examples");
        ValidateButton(complete);
        var back = setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SetupBack");
        ValidateButton(back);
        ValidateButton(setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SetupSkipModules"));
        var moduleChoices = setup.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Name?.StartsWith("Setup") == true).ToArray();
        if (moduleChoices.Length != 4 || moduleChoices.Any(c => string.IsNullOrEmpty(Avalonia.Automation.AutomationProperties.GetName(c))))
            throw new Exception("Module choices were missing or not named");
        back.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (!Equals(setup.GetVisualDescendants().OfType<ComboBox>().Single(x => x.Name == "SetupGlassScene").SelectedValue, "Dusk"))
            throw new Exception("Going back lost the selected scene");
        using var image = new RenderTargetBitmap(new PixelSize((int)size.Width,(int)size.Height));
        image.Render(setup); image.Save($"desktop-qa/appearance-514-{size.Width}-{locale}.png", PngBitmapEncoderOptions.Default);
        setup.Close();

        void ValidateButton(Button button)
        {
            var start = button.TranslatePoint(new Point(0,0), setup)!.Value;
            var end = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), setup)!.Value;
            if (Math.Min(start.X, end.X) < -.5 || Math.Max(start.X, end.X) > size.Width + .5 ||
                Math.Min(start.Y, end.Y) < -.5 || Math.Max(start.Y, end.Y) > size.Height + .5)
                throw new Exception($"Onboarding action clipped at {locale} {size}: {button.Name}, {start}..{end}");
        }
    }

    var marker = AppearanceSetupWindow.MarkerPath;
    // The full smoke suite must not write a real marker; only its dedicated mode has a disposable data dir.
    if (Environment.GetEnvironmentVariable("DICODE_DATA_DIR")?.Contains("dicode-onboarding-ui-", StringComparison.Ordinal) == true)
    {
        var oldMarker = Path.Combine(Path.GetDirectoryName(marker)!, "appearance-setup-503.done");
        File.WriteAllText(oldMarker, "5.0.5");
        if (!AppearanceSetupWindow.NeedsSetup(marker)) throw new Exception("An older setup marker suppressed the 5.1.4 introduction");
        var gui = config.GuiItem;
        gui.BlockManagedAdvertisingDomains = false;
        gui.BlockManagedTrackingDomains = true;
        gui.AutoCheckConnectedRoute = false;
        gui.BlockManagedUdp443 = true;
        foreach (var apply in new[] { false, true })
        {
            if (File.Exists(marker)) File.Delete(marker); // The next isolated scenario is a fresh upgrade.
            var done = false;
            var setup = new AppearanceSetupWindow(() => done = true) { Width = 320, Height = 360 };
            setup.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var finish = setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CompleteAppearanceSetup");
            finish.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            if (File.Exists(marker)) throw new Exception("Setup was marked complete after step one");
            var toggles = setup.GetVisualDescendants().OfType<CheckBox>().Where(c => c.Name?.StartsWith("Setup") == true).ToDictionary(c => c.Name!);
            if (toggles["SetupBlockAds"].IsChecked != false || toggles["SetupBlockTrackers"].IsChecked != true ||
                toggles["SetupRouteCheck"].IsChecked != false || toggles["SetupBlockUdp443"].IsChecked != true)
                throw new Exception("Existing module preferences did not load");
            toggles["SetupBlockAds"].IsChecked = true;
            toggles["SetupBlockTrackers"].IsChecked = false;
            if (gui.BlockManagedAdvertisingDomains || !gui.BlockManagedTrackingDomains)
                throw new Exception("Draft selections changed active settings before Apply");
            var action = apply ? finish : setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "SetupSkipModules");
            action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for (var i = 0; i < 200 && !done; i++) { Thread.Sleep(10); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); }
            if (!done || AppearanceSetupWindow.NeedsSetup(marker) || File.ReadAllText(marker) != "5.1.4" ||
                File.ReadAllText(oldMarker) != "5.0.5" || config.UiItem.CurrentLanguage != "en" || config.UiItem.CurrentTheme != "Dusk" ||
                gui.BlockManagedAdvertisingDomains != apply || gui.BlockManagedTrackingDomains == apply ||
                gui.AutoCheckConnectedRoute || !gui.BlockManagedUdp443)
                throw new Exception("Apply/Skip did not honor preferences and make setup one-time");
            if (apply)
            {
                var saved = ServiceLib.Handler.ConfigHandler.LoadConfig() ?? throw new Exception("Could not reload persisted onboarding settings");
                if (!saved.GuiItem.BlockManagedAdvertisingDomains || saved.GuiItem.BlockManagedTrackingDomains ||
                    saved.GuiItem.AutoCheckConnectedRoute || !saved.GuiItem.BlockManagedUdp443)
                    throw new Exception("Applied module preferences were not persisted in the real desktop configuration");
            }
        }
    }
    config.UiItem.CurrentLanguage = oldLanguage;
    config.UiItem.CurrentTheme = oldTheme;
    Console.WriteLine("PASS 5.1.4 onboarding on narrow RTL and wide LTR, accessible language/appearance and keyboard continuation");
}

static void VerifyGlassIndicators()
{
    // The stock Glass control states need shape/position as well as color.
    foreach (var dark in new[] { false, true })
    {
        AppManager.Instance.Config.UiItem.AppearanceStyle = "glass";
        ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { Application.Current, dark ? "Dark" : "Light", dark });
        var toggle = new ToggleSwitch();
        var check = new CheckBox();
        var radio = new RadioButton();
        var controlHost = new Window { Width = 320, Height = 290, Content = new StackPanel { Children = { toggle, check, radio } } };
        controlHost.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var track = toggle.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "SwitchBackgroundBorder");
        var uncheckedColor = ((ISolidColorBrush)track.Background!).Color;
        if (!controlHost.Classes.Contains("DicodeGlassControls") || !Equals(toggle.OffContent, "خاموش") || !Equals(toggle.OnContent, "روشن"))
            throw new Exception("Glass switch labels are not available");
        toggle.IsChecked = check.IsChecked = radio.IsChecked = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Thread.Sleep(260); // Wait for the stock indicator transition to tick.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var checkedColor = ((ISolidColorBrush)track.Background!).Color;
        var checkGlyph = check.GetVisualDescendants().OfType<PathIcon>().Single(c => c.Name == "CheckGlyph");
        var radioDot = radio.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Single(c => c.Name == "CheckGlyph");
        var checkFrame = check.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "NormalRectangle");
        if (check.Padding.Left < 9 || check.MinHeight < 42 || checkFrame.CornerRadius.TopLeft < 6
            || !Application.Current!.TryFindResource("DicodeGlassCheckGlyph", out var glyphResource)
            || !ReferenceEquals(checkGlyph.Data, glyphResource))
            throw new Exception("Glass checkbox did not use padded custom check styling");
        if (uncheckedColor == checkedColor || !checkGlyph.IsVisible || !radioDot.IsVisible)
            throw new Exception($"Glass states not distinct: track {uncheckedColor} -> {checkedColor}; check visible {checkGlyph.IsVisible}; dot visible {radioDot.IsVisible}");
        controlHost.Close();
        Console.WriteLine($"PASS Glass switch, checkbox and radio cues, dark={dark}");
    }
}

static void VerifyProfilesLayout(int viewportWidth)
{
    var width = viewportWidth;
    foreach (var rtl in new[] { false, true })
    foreach (var dark in new[] { false, true })
    {
        // Older preferences shouldn't disable Glass.
        AppManager.Instance.Config.UiItem.AppearanceStyle = width == 320 ? "classic" : "glass";
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        ServiceLib.Resx.ResUI.Culture = new CultureInfo(rtl ? "fa-IR" : "en-US");
        typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { Application.Current, dark ? "Dark" : "Light", dark });
        var view = new ProfilesView { Width = width, Height = 720,
            FlowDirection = rtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight };
        var list = view.FindControl<ListBox>("lstProfiles")!;
        var run = new ProbeRunModel { IsRunning = true, Total = 163, Name = rtl ? "پینگ" : "Latency" };
        for (var i = 0; i < 80; i++) run.Complete(i.ToString());
        view.FindControl<ItemsControl>("diagnosticRuns")!.ItemsSource = new[] { run };
        view.FindControl<Border>("emptyProfiles")!.IsVisible = false;
        list.ItemsSource = new[] {
            new ProfileItemModel { RowNumber = 1, Remarks = "Germany · مسیر آلمان", Address = "edge.example.net", ConfigType = EConfigType.VLESS, IpInfo = "DE 203.0.113.1", DelayVal = "42 ms", SpeedVal = "18.6 MB/s", SecurityInfo = "TLS", SanctionsInfo = "5/5", IsActive = true },
            new ProfileItemModel { RowNumber = 2, Remarks = "Finland · یک نام بسیار طولانی برای بررسی چیدمان و جلوگیری از بیرون‌زدگی ردیف", Address = "long-address-for-layout-check.example.net", ConfigType = EConfigType.Trojan, IpInfo = "FI 203.0.113.2", DelayVal = "76 ms", SpeedVal = "12.4 MB/s", SecurityInfo = "TLS", IsSanctionsTesting = true },
            new ProfileItemModel { RowNumber = 3, Remarks = "Unknown location", Address = "example.net", ConfigType = EConfigType.VLESS, IsLocationTesting = true, IsLatencyTesting = true }
        };
        var window = new Window { Width = width, Height = 720, Content = view };
        window.Show();
        view.Measure(new Size(width, 720)); view.Arrange(new Rect(0, 0, width, 720));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Console.WriteLine($"Viewport: {list.Bounds}, realized {list.GetVisualDescendants().OfType<ListBoxItem>().Count()}");
        if (list.GetVisualDescendants().OfType<ListBoxItem>().Count() == 0) throw new Exception("Profile rows were not realized");
        if (width == 1180 && !rtl && !dark)
        {
            void ClickRow(int index, RawInputModifiers modifiers = RawInputModifiers.None)
            {
                var container = list.ContainerFromIndex(index) ?? throw new Exception("Profile row was not realized");
                var target = container.TranslatePoint(new Point(100, container.Bounds.Height / 2), window)
                    ?? throw new Exception("Profile row is outside the window");
                window.MouseDown(target, MouseButton.Left, modifiers);
                window.MouseUp(target, MouseButton.Left, modifiers);
            }

            void ExpectRows(params int[] expected)
            {
                var actual = list.SelectedItems!.Cast<ProfileItemModel>().Select(x => x.RowNumber).Order();
                if (!actual.SequenceEqual(expected)) throw new Exception("Profile click selected an unexpected set");
            }

            ClickRow(0);
            ClickRow(1);
            ExpectRows(2);
            ClickRow(0, RawInputModifiers.Control);
            ExpectRows(1, 2);
            ClickRow(0, RawInputModifiers.Control);
            ExpectRows(2);
            ClickRow(2, RawInputModifiers.Shift);
            ExpectRows(3);
            ClickRow(1, RawInputModifiers.Control);
            ExpectRows(2, 3);
            ClickRow(2);
            ExpectRows(3);
            Console.WriteLine("PASS profile single-click, Ctrl toggle and Shift click");
        }
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 720));
        bitmap.Render(view);
        bitmap.Save($"desktop-qa/profiles-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}.png", PngBitmapEncoderOptions.Default);
        var progress = view.FindControl<ItemsControl>("diagnosticRuns")!.GetVisualDescendants().OfType<ProgressBar>().Single();
        if (!progress.IsEffectivelyVisible) throw new Exception("In-progress latency card is hidden");
        for (var i = 80; i < 163; i++) run.Complete(i.ToString());
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (progress.IsEffectivelyVisible || !run.IsRunning)
            throw new Exception("Finished latency card remained visible during result cleanup");
        list.ItemsSource = Enumerable.Range(1, 163).Select(i => new ProfileItemModel {
            RowNumber = i, Remarks = "Server " + i, Address = "example.net", ConfigType = EConfigType.VLESS
        }).ToArray();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (list.GetVisualDescendants().OfType<ListBoxItem>().Count() >= 50)
            throw new Exception("Large list did not virtualize profile rows");
        window.Close();
        Console.WriteLine($"Rendered profile list {width}px / {(rtl ? "rtl" : "ltr")} / {(dark ? "dark" : "light")}");
    }
}

static void VerifyReports()
{
    var reports = new ServiceLib.ViewModels.MsgViewModel();
    ServiceLib.Events.AppEvents.SendMsgViewRequested.Publish("2026-10-08 12:00:00-INFO visible startup record");
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (!reports.LogItems.Any(x => x.Content.Contains("visible startup record"))) throw new Exception("Reports did not receive live events");
    reports.AutoRefresh = false;
    ServiceLib.Events.AppEvents.SendMsgViewRequested.Publish("2026-10-08 12:00:01-INFO retained while paused");
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    reports.AutoRefresh = true;
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (!reports.LogItems.Any(x => x.Content.Contains("retained while paused"))) throw new Exception("Paused reports discarded events");
    reports.Clear(); reports.MsgFilter = "INFO";
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (reports.LogItems.Count != 0) throw new Exception("Cleared reports reappeared");
    Console.WriteLine("Reports live, pause/resume, and clear checks passed");
}

static void VerifyHomeShell()
{
    foreach (var size in new[] { new Size(320, 360), new Size(480, 360), new Size(640, 360), new Size(900, 520), new Size(1180, 720) }) {
        var shell = new MainWindow { Width = size.Width, Height = size.Height, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var updateButton = shell.FindControl<Button>("btnNewUpdate")!;
        updateButton.IsVisible = true; // Reproduce the reported overlap trigger.
        var cancelRefresh = shell.FindControl<Button>("headerCancelRefresh")!;
        ((Grid)cancelRefresh.Parent!).IsVisible = true;
        cancelRefresh.FontSize = 26;
        shell.FindControl<ContentControl>("contentStatusBarView")!.Content = new StatusBarView();
        shell.FindControl<Border>("preparationOverlay")!.IsVisible = false;
        shell.Show();
        typeof(MainWindow).GetMethod("ShowPage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(shell, new object[] { "home" });
        shell.FindControl<Panel>("pageHome")!.Transitions = null;
        shell.FindControl<Panel>("pageHome")!.Opacity = 1;
        shell.Measure(size); shell.Arrange(new Rect(size));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Thread.Sleep(300); // Let the real page transition finish before capturing.
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var toolbar = shell.FindControl<WrapPanel>("headerTools")!;
        foreach (var button in toolbar.Children.OfType<Button>()) button.FontSize = 26;
        shell.Measure(size); shell.Arrange(new Rect(size));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Rect BoundsInShell(Control control)
        {
            // An RTL layout can mirror a left/right corner. Translate both points.
            var start = control.TranslatePoint(default, shell) ?? throw new Exception("Detached header control");
            var end = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), shell)
                ?? throw new Exception("Detached header control");
            return new Rect(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
                Math.Abs(end.X - start.X), Math.Abs(end.Y - start.Y));
        }
        var rects = toolbar.Children.Where(c => c.IsVisible && c.Bounds.Width > 0).Select(BoundsInShell).ToArray();
        for (var i = 0; i < rects.Length; i++)
        for (var j = i + 1; j < rects.Length; j++)
            if (rects[i].Intersects(rects[j])) throw new Exception($"Update toolbar overlaps at {size}");
        var headerRect = BoundsInShell(shell.FindControl<Border>("mainHeader")!);
        var brand = BoundsInShell(shell.FindControl<Image>("brandIcon")!);
        if (brand.Center.X > headerRect.Center.X || rects.Any(r => r.Intersects(brand)))
            throw new Exception($"Brand icon is not anchored on the physical left at {size}: {brand}");
        foreach (var rect in rects.Append(BoundsInShell(cancelRefresh)))
            if (rect.X < headerRect.X - 1 || rect.Right > headerRect.Right + 1 ||
                rect.Y < headerRect.Y - 1 || rect.Bottom > headerRect.Bottom + 1)
                throw new Exception($"Toolbar control clipped at {size}: {rect}, header: {headerRect}");
        Console.WriteLine($"PASS visible update button and large-font header at {size}");
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)size.Width, (int)size.Height));
        bitmap.Render(shell);
        bitmap.Save($"desktop-qa/home-{size.Width}-{size.Height}.png", PngBitmapEncoderOptions.Default);
        shell.Hide();
        Console.WriteLine($"Rendered Home shell {size}");
    }
}

static void VerifyHomeMaterial()
{
    // Home keeps one Glass material in both the neutral and colored scenes.
    foreach (var width in new[] { 244, 360, 640, 1100 })
    foreach (var rtl in new[] { false, true })
    {
        var model = new ServiceLib.ViewModels.StatusBarViewModel {
            IsConnected = true, RunningServerDisplay = "Firefox VPN · Frankfurt · REC · 127.0.0.1",
            ConnectionStatusText = rtl ? "متصل؛ برای قطع کلیک کنید" : "Connected · click to disconnect",
            PingDisplay = rtl ? "پینگ: ۸۵ ms" : "Ping: 85 ms",
            LocationCountry = "DE", LocationDisplay = "DE", InboundDisplay = "Local · mixed:10808",
            InboundLanDisplay = "LAN · —", DownloadRate = "198.8 MB/s", UploadRate = "81.3 MB/s",
            DownloadTotal = "10.9 GB", UploadTotal = "441.1 MB",
        };
        ServiceLib.Resx.ResUI.Culture = new CultureInfo(rtl ? "fa-IR" : "en-US");
        var home = new StatusBarView { ViewModel = model, FlowDirection = rtl
            ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight };
        var window = new Window { Width = width, Height = 470, Content = home };
        window.Show();
        foreach (var scene in new[] { rtl ? "Dark" : "Light", rtl ? "NightSky" : "Desert" })
        {
            var dark = rtl;
            Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { Application.Current, scene, dark });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var size = new Size(width, 470);
            home.Measure(size); home.Arrange(new Rect(size));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var sections = home.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("HomeSection")).ToArray();
            var frame = home.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("HomeFrame"));
            var power = home.FindControl<Button>("btnToggleConnection")!;
            var metrics = home.FindControl<WrapPanel>("homeMetrics")!;
            if (!home.Classes.Contains("DicodeGlassHome") || sections.Length != 2
                || sections.Any(b => b.BorderThickness.Left != 0))
                throw new Exception($"Home scope/style mismatch at {width}, scene={scene}, classes={home.Classes}, sections={string.Join(',', sections.Select(b => b.BorderThickness.Left))}");
            if (frame.MaxWidth != 912 || power.Command is null ||
                !home.FindControl<Button>("btnSmartConnection")!.IsVisible)
                throw new Exception($"Home lost its resize, toggle or smart connection surface at {width}");
            if (metrics.Children.Any(c => c.Bounds.Width <= 0 ||
                c.Bounds.Width + c.Margin.Left + c.Margin.Right > metrics.Bounds.Width + 1))
                throw new Exception($"Glass metrics overflow at {width}");
            var floatingStatus = home.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("GlassHomeStatus"));
            if (!floatingStatus.IsVisible || floatingStatus.Bounds.Height <= 0)
                throw new Exception($"Home connection status is clipped or in the wrong appearance at {width}");
            {
                var connected = power.Background;
                var hadConnected = power.Classes.Contains("Connected");
                model.IsConnected = false;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                if (!hadConnected || power.Classes.Contains("Connected") || Equals(power.Background, connected))
                    throw new Exception($"Glass Home power lacks a distinct state: class {hadConnected}→{power.Classes.Contains("Connected")}; color {connected}→{power.Background}");
                model.IsConnected = true;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var metricCards = metrics.Children;
                var expectedStack = metrics.Bounds.Width < Math.Max(292, home.FontSize * 19);
                if ((metricCards[1].Bounds.Top > metricCards[0].Bounds.Top) != expectedStack)
                    throw new Exception($"Glass traffic cards have the wrong stack layout at width {width}");
            }
            if (home.FindControl<TextBlock>("txtRunningServerDisplay")!.Text != model.RunningServerDisplay)
                throw new Exception("Glass Home lost live route data");
            using var bitmap = new RenderTargetBitmap(new PixelSize(width, 470));
            bitmap.Render(home);
            bitmap.Save($"desktop-qa/home-material-{width}-{(rtl ? "rtl" : "ltr")}-{scene}.png", PngBitmapEncoderOptions.Default);
            Console.WriteLine($"PASS Home material/layout and live route: {width}px scene={scene} rtl={rtl}");
        }
        window.Close();
    }
}

static void VerifyOptionSettings()
{
    // SetupWithoutStarting has no desktop lifetime startup. Seed the same live
    // palette and localized captions that App.OnFrameworkInitializationCompleted
    // applies before a real settings view opens; other process shards cannot do it for us.
    var culture = CultureInfo.GetCultureInfo("fa");
    ServiceLib.Resx.ResUI.Culture = culture;
    typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).Assembly
        .GetType("v2rayN.Desktop.Common.DesktopLiveLanguage", throwOnError: true)!
        .GetMethod("UpdateCaptions", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, new object[] { culture });
    typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel)
        .GetMethod("RefreshAppearance", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, null);
    var expectedHeader = ServiceLib.Resx.ResUI.TbSettingsCore;
    if (!Application.Current!.TryFindResource("DicodeLoc.TbSettingsCore", out var caption)
        || !Equals(caption, expectedHeader))
        throw new Exception("Startup localization did not publish the real settings tab caption");

    foreach (var width in new[] { 320, 640, 1180 }) {
        var view = new OptionSettingView { Width = width, Height = 640, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var window = new Window { Width = width, Height = 640, Content = view };
        window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Thread.Sleep(100); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var tab = view.GetVisualDescendants().OfType<TabControl>().Single();
        if (tab.Items.OfType<TabItem>().First().Header is not string title || title != expectedHeader)
            throw new Exception("The actual Core settings tab did not resolve its Persian caption");
        var port = view.FindControl<TextBox>("txtlocalPort")!;
        if (width < 620 && (Grid.GetColumn(port) != 0 || port.Bounds.Width > width)) throw new Exception("Settings input did not adapt to narrow viewport");
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 640)); bitmap.Render(view);
        bitmap.Save($"desktop-qa/settings-{width}.png", PngBitmapEncoderOptions.Default);
        if (width == 320)
        {
            tab.SelectedItem = view.FindControl<TabItem>("tabSystemproxy")!;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var warning = view.FindControl<TextBlock>("windowsProxyRestoreWarning")!;
            if (warning.IsVisible != OperatingSystem.IsWindows())
                throw new Exception("Windows proxy warning visibility does not match the host platform");
            // Linux headless: emulate only the notice's visibility; never touch proxy settings.
            warning.SetCurrentValue(Visual.IsVisibleProperty, true);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var persian = ServiceLib.Resx.ResUI.ResourceManager.GetString("TbSettingsWindowsProxyRestoreWarning", culture);
            if (string.IsNullOrWhiteSpace(persian) || !persian.Contains("ویندوز") || warning.Text != persian
                || warning.TextWrapping != Avalonia.Media.TextWrapping.Wrap
                || warning.Bounds.Width <= 0 || warning.Bounds.Width > width || warning.Bounds.Height <= warning.FontSize)
                throw new Exception("Persian Windows proxy warning did not resolve and wrap at 320px");
            var english = CultureInfo.GetCultureInfo("en");
            var captions = typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).Assembly
                .GetType("v2rayN.Desktop.Common.DesktopLiveLanguage", throwOnError: true)!
                .GetMethod("UpdateCaptions", BindingFlags.Static | BindingFlags.NonPublic)!;
            captions.Invoke(null, new object[] { english });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            if (warning.Text == persian || warning.Text?.Contains("Do not change system proxy") != true)
                throw new Exception("The already-open Windows proxy warning did not localize live");
            captions.Invoke(null, new object[] { culture });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        window.Close(); Console.WriteLine($"Rendered responsive settings {width}px");
    }
}

static void VerifyWindowCaption()
{
    // Exercise the actual Windows custom caption using the headless layout backend.
    var attachCaption = typeof(v2rayN.Desktop.App).Assembly.GetType("v2rayN.Desktop.Common.WindowChrome")!
        .GetMethod("Attach", BindingFlags.Static | BindingFlags.NonPublic)!;
    foreach (var width in new[] { 320, 480, 1200 })
    foreach (var rtl in new[] { false, true })
    foreach (var dark in new[] { false, true })
    {
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var box = new Window {
            Width = width, Height = 360, ShowInTaskbar = true, Content = new Border(),
            Title = rtl ? "DicodePing | اجرا به‌عنوان مدیر" : "DicodePing | Running as administrator",
            FlowDirection = rtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight,
        };
        box.Resources["DicodeGlassEnabled"] = true;
        attachCaption.Invoke(null, new object[] { box });
        box.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var caption = box.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "DicodeWindowCaption");
        var frame = box.GetVisualDescendants().OfType<Grid>().Single(c => c.Name == "DicodeGlassFrame");
        if (frame.Clip is not RectangleGeometry { RadiusX: 14, RadiusY: 14 })
            throw new Exception("Glass client frame has no rounded clip");
        box.Resources["DicodeGlassEnabled"] = false;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (frame.Clip is not null) throw new Exception("Classic custom caption unexpectedly clips the window");
        box.Resources["DicodeGlassEnabled"] = true;
        var buttons = caption.GetVisualDescendants().OfType<Button>().ToDictionary(c => c.Name!);
        var minimize = buttons["DicodeCaptionMinimize"];
        var maximize = buttons["DicodeCaptionMaximize"];
        var close = buttons["DicodeCaptionClose"];
        if (box.WindowDecorations != WindowDecorations.None || !box.ExtendClientAreaToDecorationsHint
            || caption.TranslatePoint(default, box)?.Y != 0)
            throw new Exception("Custom caption is not flush with the top edge");
        foreach (var button in new[] { minimize, maximize, close }) {
            var a = button.TranslatePoint(default, box)!.Value;
            var b = button.TranslatePoint(new Point(button.Bounds.Width, button.Bounds.Height), box)!.Value;
            if (!button.IsVisible || Math.Min(a.X,b.X) < 0 || Math.Max(a.X,b.X) > box.ClientSize.Width + 0.1
                || Avalonia.Automation.AutomationProperties.GetName(button) is not { Length: > 0 })
                throw new Exception($"Caption button {button.Name} is clipped or inaccessible");
        }
        var glyph = (Avalonia.Controls.Shapes.Rectangle)minimize.Content!;
        if (glyph.Bounds.Width < 10 || glyph.Bounds.Height < 1 || glyph.Fill is null)
            throw new Exception("Minimize glyph has no painted area");
        maximize.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (box.WindowState != WindowState.Maximized || frame.Clip is not null)
            throw new Exception("Caption did not maximize or maximized window kept its rounded client clip");
        maximize.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (box.WindowState != WindowState.Normal) throw new Exception("Caption did not restore");
        minimize.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (box.WindowState != WindowState.Minimized) throw new Exception("Caption did not minimize");
        box.WindowState = WindowState.Normal;
        close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (box.IsVisible) throw new Exception("Caption did not close");
        Console.WriteLine($"PASS custom caption flush, visible and functional: {width}px / RTL={rtl} / dark={dark}");
    }
}

static void VerifyFoxLayout()
{
    // The new Fox page uses the same theme controls and remains scrollable at narrow sizes.
    foreach (var width in new[] { 320, 580 })
    foreach (var rtl in new[] { false, true })
    foreach (var dark in new[] { false, true })
    {
        AppManager.Instance.Config.UiItem.AppearanceStyle = "glass";
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        ServiceLib.Resx.ResUI.Culture = new CultureInfo(rtl ? "fa-IR" : "en-US");
        // This layout fixture never activates account/connect actions; the old hidden
        // MainWindow's ViewModel was null, so do not allocate another unused shell.
        var fox = new FoxWindow(null!) { Width = width, Height = 500, FlowDirection = rtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight };
        fox.Show();
        foreach (var code in new string?[] { null, "", " ", "REC", "de", "NL", "ZZ", "invalid" }) {
            var item = FoxUi.CountryTemplate().Build(code);
            if (item is not StackPanel) throw new Exception("Fox country template failed to render a recycled/null item");
        }
        var countries = fox.GetVisualDescendants().OfType<FoxCountryPicker>().Single(c => c.Name == "FoxCountrySelector");
        countries.ItemsSource = Enumerable.Range(0, 60).Select(i => new[] { "REC", "DE", "NL", "ZZ" }[i % 4]).ToArray();
        countries.SelectedIndex = 1; countries.IsDropDownOpen = true; Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        countries.SelectedItem = null; countries.ItemsSource = new[] { "REC", "JP" }; Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        countries.IsDropDownOpen = false; countries.SelectedIndex = 0;
        countries.SearchText = "JP"; Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (countries.VisibleCountryCount != 1) throw new Exception("Country search did not filter by code");
        if (!Equals(countries.SelectedItem, "REC")) throw new Exception("Filtering changed the selected country");
        foreach (var code in new[] { "us", "de", "jp" })
            if (!Avalonia.Platform.AssetLoader.Exists(new Uri($"avares://DicodePing/Assets/Flags/{code}.png"))) throw new Exception("Missing bundled country flag " + code);
        countries.SearchText = "";
        fox.FontSize = 24;

        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { Application.Current, dark ? "Dark" : "Light", dark });
        fox.Measure(new Size(width,500)); fox.Arrange(new Rect(0,0,width,500)); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var tabs = fox.GetVisualDescendants().OfType<TabControl>().Single();
        if (tabs.Items.Count != 2 || tabs.SelectedIndex != 0 || tabs.SelectedContent is not ScrollViewer)
            throw new Exception("Fox connection tab is missing its scrollable content");
        var tabSeparator = tabs.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "PART_BorderSeparator");
        var selectedTab = (TabItem)tabs.Items[0]!;
        var selectedPill = selectedTab.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "PART_RootBorder");
        if (!(tabs.CornerRadius.TopLeft >= 18 && selectedPill.CornerRadius.TopLeft == 15 && !tabSeparator.IsVisible))
            throw new Exception("Fox tabs did not respect the selected appearance");
        tabs.SelectedIndex = 1;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (tabs.SelectedContent is not ScrollViewer)
            throw new Exception("Fox accounts tab is missing its scrollable content");
        foreach (var control in fox.GetVisualDescendants().OfType<TextBox>())
            if (control.Bounds.Width > width) throw new Exception("Fox input overflowed its viewport");
        using var bitmap = new RenderTargetBitmap(new PixelSize(width,500)); bitmap.Render(fox);
        bitmap.Save($"desktop-qa/fox-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}.png", PngBitmapEncoderOptions.Default);
        fox.Close(); Console.WriteLine($"PASS Fox tabs {width}px / RTL={rtl} / dark={dark}");
    }
}

static void VerifySettingsAndProxies()
{
    // Keep real settings panels reachable through both levels and expose useful proxy fallback.
    foreach (var width in new[] { 320, 920 })
    {
        var model = new ServiceLib.ViewModels.MainWindowViewModel();
        var shell = new MainWindow { ViewModel = model, Width = width, Height = 470 };
        shell.FindControl<Border>("preparationOverlay")!.IsVisible = false;
        shell.Show();
        var navigate = typeof(MainWindow).GetMethod("ShowPage", BindingFlags.Instance | BindingFlags.NonPublic)!;
        navigate.Invoke(shell, new object[] { "settings" });
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var menu = shell.FindControl<Border>("settingsModeMenu")!;
        var tabs = shell.FindControl<Grid>("settingsTabs")!;
        void Click(string name) => shell.FindControl<Button>(name)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (!menu.IsVisible || tabs.IsVisible) throw new Exception("Settings did not start at the category menu");
        Click("settingsSimpleMode");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (menu.IsVisible || !tabs.IsVisible || tabs.Children.SingleOrDefault(view => view.IsVisible) is not GlassAppearanceOptions)
            throw new Exception("Basic settings lost real appearance options");
        Click("settingsBack"); Click("settingsAdvancedMode");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (tabs.Children.SingleOrDefault(view => view.IsVisible) is not OptionSettingView || !shell.FindControl<WrapPanel>("advancedSettingsLinks")!.IsVisible)
            throw new Exception("Advanced settings lost real preferences");
        var dns = shell.FindControl<WrapPanel>("advancedSettingsLinks")!.Children.OfType<Button>().Single(b => b.Tag?.ToString() == "4");
        dns.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        if (tabs.Children.SingleOrDefault(view => view.IsVisible) is not DNSSettingView) throw new Exception("Advanced DNS button opens the wrong view");

        navigate.Invoke(shell, new object[] { "proxies" });
        var fallback = shell.FindControl<ScrollViewer>("proxyUnavailablePanel")!;
        var groups = shell.FindControl<ContentControl>("tabProxies")!;
        model.ShowClashUI = false;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (!fallback.IsVisible || groups.IsVisible) throw new Exception("Proxy fallback is blank or fake");
        model.ShowClashUI = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (fallback.IsVisible || !groups.IsVisible) throw new Exception("Live proxy groups are hidden");
        model.ShowClashUI = false;
        Click("proxyOpenProfiles");
        if (!shell.FindControl<Panel>("pageProfiles")!.IsVisible) throw new Exception("Proxy fallback action did not open profiles");
        shell.Hide();
        Console.WriteLine($"PASS settings categories, actual DNS view and proxy fallback at {width}px");
    }
}

static void VerifyChooser()
{
    // Open the actual nested popups rather than testing only control property defaults.
    foreach (var windowSize in new[] { new Size(320, 360), new Size(640, 480) })
    {
        ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { Application.Current, "Dark", true });
        var chooser = new ThemeSettingView { FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var host = new Window
        {
            Width = windowSize.Width, Height = windowSize.Height,
            Content = new Panel { Children = { chooser } },
        };
        chooser.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right;
        chooser.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        host.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var trigger = chooser.FindControl<Button>("chooserButton")!;
        var flyout = (Flyout)trigger.Flyout!;
        flyout.ShowAt(trigger);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var viewport = chooser.FindControl<ScrollViewer>("chooserViewport")!;
        var presenter = viewport.GetVisualAncestors().OfType<FlyoutPresenter>().Single();
        if (presenter.Bounds.Width > windowSize.Width || presenter.Bounds.Height > windowSize.Height ||
            viewport.FlowDirection != Avalonia.Media.FlowDirection.RightToLeft ||
            !presenter.Classes.Contains("DicodeThemeGlass"))
            throw new Exception($"Theme chooser failed size, direction, or appearance at {windowSize}");
        var font = chooser.FindControl<ComboBox>("cmbCurrentFontSize")!;
        font.IsDropDownOpen = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var popup = font.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().Single();
        var list = popup.Child!.GetVisualDescendants().OfType<ScrollViewer>().Single();
        if (!popup.IsOpen || list.Viewport.Height <= 0 ||
            list.Viewport.Height > font.MaxDropDownHeight + 1 ||
            list.Extent.Height <= list.Viewport.Height ||
            !font.Classes.Contains("DicodeThemeGlass"))
            throw new Exception($"Font chooser did not open a bounded scrollable popup at {windowSize}: {list.Extent}, {list.Viewport}");
        font.IsDropDownOpen = false;
        flyout.Hide();
        host.Close();
        Console.WriteLine($"PASS bounded RTL theme chooser and scrollable font popup {windowSize}");
    }
}

static void VerifyUpdater()
{
    // Both placements bind to the same updater state; no requests or downloads in this fixture.
    {
        var model = new ServiceLib.ViewModels.CheckUpdateViewModel();
        var tab = new CheckUpdateView { ViewModel = model, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var modal = new CheckUpdateView { ViewModel = model, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
        var dialogs = new DialogHostAvalonia.DialogHost { Identifier = "updater-smoke", Content = tab };
        var window = new Window { Width = 320, Height = 360, Content = dialogs };
        window.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        _ = DialogHostAvalonia.DialogHost.Show(modal, "updater-smoke");
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        foreach (var item in model.CheckUpdateModels) item.IsSelected = false;
        var check = modal.FindControl<Button>("btnCheckOnly")!;
        if (check.Command is null || !check.Command.CanExecute(check.CommandParameter))
            throw new Exception("Check only button is not connected");
        check.Command.Execute(check.CommandParameter);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        foreach (var view in new[] { tab, modal })
        {
            var viewport = view.FindControl<ScrollViewer>("updateViewport")!;
            var status = view.FindControl<TextBlock>("updateRunStatus")!;
            var components = view.FindControl<ItemsControl>("lstCheckUpdates")!;
            if (viewport.Bounds.Width is <= 0 or > 320 || viewport.Extent.Height <= viewport.Viewport.Height ||
                components.ItemCount == 0 || !string.Equals(status.Text, model.RunStatus, StringComparison.Ordinal))
                throw new Exception($"Updater lost responsive scroll, components, or shared state: {viewport.Bounds}, {viewport.Extent}, {viewport.Viewport}, {components.ItemCount}, {status.Text}");
            var action = view.FindControl<Button>("btnCheckUpdate")!;
            if (action.Bounds.Width is <= 0 or > 300)
                throw new Exception("Update action did not fit a narrow viewport");
        }
        if (model.IsUpdating || !(model.RunStatus.Contains("Select at least one", StringComparison.Ordinal) ||
            model.RunStatus.Contains("حداقل یک", StringComparison.Ordinal)))
            throw new Exception("An empty selection should end immediately with a useful message");

        var reloads = 0;
        using var subscription = model.ReloadRequested.AsObservable().Subscribe(_ => reloads++);
        var finish = typeof(ServiceLib.ViewModels.CheckUpdateViewModel)
            .GetMethod("UpdateFinished", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Task)finish.Invoke(model, null)!).GetAwaiter().GetResult();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        if (reloads != 0) throw new Exception("Empty updater result requested proxy reload");
        if (dialogs.IsOpen) DialogHostAvalonia.DialogHost.Close("updater-smoke");
        window.Close();
        Console.WriteLine("PASS shared tab and modal updater state, responsive RTL and no-op core reload guard at 320×360");
    }
}

static void VerifyRanking()
{
    // Real Profiles screen: only reported quota is shown, and named ranking actions keep their direction.
    {
        var config = AppManager.Instance.Config;
        var previousSub = config.SubIndexId;
        var subId = "profile-ranking-smoke-" + Guid.NewGuid().ToString("N");
        void PumpUntil(Func<bool> ready)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!ready() && DateTime.UtcNow < deadline)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            if (!ready()) throw new Exception("Profiles quota/ranking smoke timed out");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        void Complete(Task task)
        {
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        config.SubIndexId = subId;
        var model = new ServiceLib.ViewModels.ProfilesViewModel();
        var profiles = new ProfilesView
        {
            ViewModel = model, DataContext = model, FlowDirection = FlowDirection.RightToLeft,
        };
        var host = new Window { Width = 320, Height = 520, Content = profiles };
        host.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var quota = profiles.FindControl<Border>("subscriptionQuotaCard")!;
        var low = profiles.FindControl<Button>("btnLowestLatency")!;
        var high = profiles.FindControl<Button>("btnHighestSpeed")!;
        try
        {
            Complete(model.RefreshSubscriptions());
            var all = model.SubItems.FirstOrDefault(item => string.IsNullOrEmpty(item.Id))
                ?? new ServiceLib.Models.Entities.SubItem { Remarks = "All servers" };
            void SelectAllowance(string name, long total)
            {
                var subscription = new ServiceLib.Models.Entities.SubItem
                    { Id = subId, Remarks = name, TotalBytes = total, DownloadBytes = 1024 };
                config.SubIndexId = subId;
                model.SubItems.ReplaceRange(new[] { all, subscription });
                config.SubIndexId = subId;
                model.SelectedSub = subscription;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            SelectAllowance("No allowance", 0);
            if (quota.IsVisible || model.HasSubscriptionQuota)
                throw new Exception("Quota card rendered without a reported allowance");

            SelectAllowance("Provider allowance", 1024 * 1024);
            if (!quota.IsVisible || !model.SubscriptionQuota.Contains("Provider allowance", StringComparison.Ordinal))
                throw new Exception("Quota card failed to show a reported allowance");
            SelectAllowance("No allowance again", 0);
            if (quota.IsVisible) throw new Exception("Stale quota remained after changing subscription data");

            foreach (var button in new[] { low, high })
                if (button.Bounds.Width is <= 0 or > 208 || button.CornerRadius.TopLeft < 12)
                    throw new Exception("Profile ranking button failed compact rounded layout");
            if (low.Bounds.Intersects(high.Bounds))
                throw new Exception("Profile ranking buttons overlapped at 320px");

            var profilesForTest = new[] { (Id: subId + "-slow", Latency: 130, Speed: 90),
                (Id: subId + "-fast", Latency: 10, Speed: 20), (Id: subId + "-unknown", Latency: -1, Speed: 0) };
            foreach (var item in profilesForTest)
            {
                Complete(ServiceLib.Helper.SQLiteHelper.Instance.ReplaceAsync(new ServiceLib.Models.Entities.ProfileItem
                {
                    IndexId = item.Id, Subid = subId, ConfigType = EConfigType.SOCKS,
                    Remarks = item.Id, Address = "example.invalid", Port = 1080,
                }));
                ProfileExManager.Instance.SetTestDelay(item.Id, item.Latency);
                ProfileExManager.Instance.SetTestSpeed(item.Id, item.Speed);
            }

            var refreshCount = 0;
            using var refreshed = model.RefreshServersRequested.AsObservable().Subscribe(_ => Interlocked.Increment(ref refreshCount));
            void AssertRanking(Button action, string expected)
            {
                var before = Volatile.Read(ref refreshCount);
                action.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                PumpUntil(() => Volatile.Read(ref refreshCount) > before);
                var results = ProfileExManager.Instance.GetProfileExs();
                Complete(results);
                var first = results.Result.Where(row => profilesForTest.Any(item => item.Id == row.IndexId)).MinBy(row => row.Sort);
                if (first?.IndexId != expected) throw new Exception("Named ranking action changed direction or did not sort real rows");
            }

            AssertRanking(low, subId + "-fast");
            AssertRanking(low, subId + "-fast");
            AssertRanking(high, subId + "-slow");
            AssertRanking(high, subId + "-slow");
            Console.WriteLine("PASS Profiles quota visibility and repeated lowest-latency/highest-speed actions at compact RTL width");
        }
        finally
        {
            config.SubIndexId = previousSub;
            host.Close();
            Complete(ServiceLib.Helper.SQLiteHelper.Instance.ExecuteAsync($"DELETE FROM ProfileItem WHERE Subid = '{subId}'"));
            Complete(ServiceLib.Helper.SQLiteHelper.Instance.ExecuteAsync(
                $"DELETE FROM ProfileExItem WHERE IndexId IN ('{subId}-slow', '{subId}-fast', '{subId}-unknown')"));
        }
    }
}

static void VerifyMainModules()
{
    // Real navigation and shared live settings, available in the disconnected window.
    {
        Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-modules-" + Guid.NewGuid()));
        if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize Modules fixture");
        ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
        AppManager.Instance.Config.UiItem.CurrentLanguage = "fa-IR";
        var cfg = AppManager.Instance.Config;
        var shell = new MainWindow { Width = 320, Height = 470, FlowDirection = FlowDirection.RightToLeft };
        shell.FindControl<Border>("preparationOverlay")!.IsVisible = false;
        shell.Show();
        shell.FindControl<RadioButton>("navHome")!.IsChecked = true;
        shell.FindControl<RadioButton>("navModules")!.IsChecked = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var page = shell.FindControl<Panel>("pageModules")!;
        var toggles = page.GetVisualDescendants().OfType<ToggleSwitch>().ToArray();
        var ads = toggles.Single(t => t.Name == "modulesAdBlock");
        var route = toggles.Single(t => t.Name == "modulesRouteCheck");
        var trackers = toggles.Single(t => t.Name == "modulesTrackerBlock");
        var udp443 = toggles.Single(t => t.Name == "modulesUdp443");
        var locationLab = page.GetVisualDescendants().OfType<Button>().Single(t => t.Name == "modulesLocationLab");
        if (!locationLab.IsEnabled) throw new Exception("Desktop location lab is not available from modules");
        var basic = shell.FindControl<CheckBox>("simpleAutoCheck")!;
        if (!page.IsVisible || shell.FindControl<Panel>("pageHome")!.IsVisible || toggles.Length != 4 ||
            ads.IsChecked == true || trackers.IsChecked == true || udp443.IsChecked == true)
            throw new Exception("Modules navigation, default or Android-only scope is incorrect");
        void WaitFor(Func<bool> condition, string message)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition() && DateTime.UtcNow < deadline)
            {
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            if (!condition()) throw new Exception(message);
        }

        var locationHealth = ServiceLib.Services.DesktopModuleManager.Instance.ReadHealth()
            .Count(x => x.Module == ServiceLib.Services.DesktopConnectionModule.LocationLab);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            locationLab.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => shell.OwnedWindows.Any(w => w.Name == "localLocationLabWindow"),
                "Location lab did not open from the actual Modules button");
            var labWindow = shell.OwnedWindows.Single(w => w.Name == "localLocationLabWindow");
            if (locationLab.IsEnabled) throw new Exception("The launcher is enabled while its lab is open");
            var close = labWindow.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "closeLocalLocationLab");
            close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            WaitFor(() => locationLab.IsEnabled && !shell.OwnedWindows.Contains(labWindow),
                "Closing the lab did not release its launcher");
        }
        if (ServiceLib.Services.DesktopModuleManager.Instance.ReadHealth()
                .Count(x => x.Module == ServiceLib.Services.DesktopConnectionModule.LocationLab) != locationHealth)
            throw new Exception("Opening and closing the location lab alone must not count as a test");
        Console.WriteLine("PASS actual Modules location lab opens, closes and reopens without a false test receipt");

        var moduleSearch = page.GetVisualDescendants().OfType<TextBox>().Single(x => x.Name == "modulesSearch");
        moduleSearch.Text = "قوانین مسیریابی";
        var openRouting = page.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "modulesOpenManualRouting");
        var routingReceipt = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "modulesManualRoutingSummary");
        WaitFor(() => openRouting.IsEffectivelyVisible && openRouting.IsEnabled && !ads.IsEffectivelyVisible &&
            routingReceipt.Text?.Contains("گزارشی از تولید قانون تأیید نشده است", StringComparison.Ordinal) == true,
            "Manual routing is not searchable or claimed a generation receipt while disconnected");
        moduleSearch.Text = "iran smart routing";
        var checkIran = page.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "modulesIranRoutingReadSelected");
        var savedIran = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "modulesIranRoutingSavedSummary");
        (string Id, string RuleSet)[] SavedRoutePolicies()
        {
            var read = AppManager.Instance.RoutingItems();
            WaitFor(() => read.IsCompleted, "Reading saved routing policies timed out");
            return (read.GetAwaiter().GetResult() ?? []).Where(item => item.IsActive)
                .Select(item => (item.Id, item.RuleSet)).ToArray();
        }
        var activeRoutingBefore = SavedRoutePolicies();
        WaitFor(() => checkIran.IsEffectivelyVisible && openRouting.IsEffectivelyVisible && !ads.IsEffectivelyVisible,
            "The local Iran routing guidance is not accessible through the Modules search");
        checkIran.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        WaitFor(() => checkIran.IsEnabled && savedIran.Text?.Contains("آخرین بررسی:", StringComparison.Ordinal) == true,
            "The Iran routing guidance did not report the saved policy after the actual button click");
        var activeRoutingAfter = SavedRoutePolicies();
        if (!activeRoutingBefore.SequenceEqual(activeRoutingAfter))
            throw new Exception("Reading saved Iran routing changed the routing selection or its rules");
        var routingBaseline = cfg.GuiItem.ReadModulePreferences().Values;
        var activeSession = CoreManager.Instance.SessionId;
        openRouting.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var settings = shell.FindControl<Panel>("pageSettings")!;
        WaitFor(() => settings.IsVisible &&
            settings.GetVisualDescendants().OfType<RoutingSettingView>().Single().IsEffectivelyVisible,
            "The actual Modules routing button did not open the existing routing settings UI");
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != activeSession ||
            cfg.GuiItem.ReadModulePreferences().Values != routingBaseline)
            throw new Exception("Opening the routing editor must not start a connection or change preferences");
        shell.FindControl<RadioButton>("navModules")!.IsChecked = true;
        moduleSearch.Text = "";
        WaitFor(() => page.IsVisible && !settings.IsVisible, "Could not return from routing editor to Modules");
        Console.WriteLine("PASS searchable Modules routing button opens the existing editor without applying or probing");

        moduleSearch.Text = "encrypted secure dns";
        var openDns = page.GetVisualDescendants().OfType<Button>().Single(x => x.Name == "modulesOpenSecureDns");
        var dnsReceipt = page.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "modulesSecureDnsSummary");
        var dnsBefore = (cfg.SimpleDNSItem.DirectDNS, cfg.SimpleDNSItem.RemoteDNS, cfg.SimpleDNSItem.BootstrapDNS, cfg.SimpleDNSItem.Hosts);
        WaitFor(() => openDns.IsEffectivelyVisible && openDns.IsEnabled && !openRouting.IsEffectivelyVisible &&
            dnsReceipt.Text?.Contains("برای اتصال فعلی تأیید نشده است", StringComparison.Ordinal) == true,
            "Encrypted DNS entry was not searchable or reported a generation while disconnected");
        openDns.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        WaitFor(() => settings.IsVisible &&
            settings.GetVisualDescendants().OfType<DNSSettingView>().Single().IsEffectivelyVisible,
            "The actual Modules DNS button did not open the existing DNS settings UI");
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != activeSession ||
            dnsBefore != (cfg.SimpleDNSItem.DirectDNS, cfg.SimpleDNSItem.RemoteDNS, cfg.SimpleDNSItem.BootstrapDNS, cfg.SimpleDNSItem.Hosts))
            throw new Exception("Opening encrypted DNS settings started a connection or changed DNS selections");
        shell.FindControl<RadioButton>("navModules")!.IsChecked = true;
        moduleSearch.Text = "";
        WaitFor(() => page.IsVisible && !settings.IsVisible, "Could not return from DNS editor to Modules");
        Console.WriteLine("PASS searchable Modules encrypted DNS opens existing settings without altering resolver or hosts");

        var adsStatus = page.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "modulesStatusAdvertising");
        WaitFor(() => adsStatus.Text?.Contains("ابتدا یک پروفایل", StringComparison.Ordinal) == true && !ads.IsEnabled,
            "An unselected route should not enable the advertising module");
        var record = new ServiceLib.Models.Entities.ProfileItem
        {
            IndexId = Guid.NewGuid().ToString("N"), ConfigType = EConfigType.VLESS, CoreType = ECoreType.Xray,
            Address = "modules-fixture.invalid", Port = 443, Remarks = "Offline managed module fixture",
        };
        var seed = ServiceLib.Helper.SQLiteHelper.Instance.InsertAsync(record);
        WaitFor(() => seed.IsCompleted, "Could not seed a managed route in the disposable module fixture");
        if (seed.GetAwaiter().GetResult() != 1) throw new Exception("Could not write the module fixture profile");
        cfg.IndexId = record.IndexId;
        var refresh = page.GetVisualDescendants().OfType<Button>().Single(t => t.Name == "modulesRefresh");
        refresh.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        WaitFor(() => ads.IsEnabled && trackers.IsEnabled && route.IsEnabled, "Managed TUN route did not qualify the available modules");
        var udpStatus = page.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "modulesStatusUdp443");
        if (udp443.IsEnabled || cfg.GuiItem.BlockManagedUdp443 || udpStatus.Text?.Contains("TUN", StringComparison.Ordinal) != true)
            throw new Exception("Managed TUN UDP is already enforced; it must not appear as a selectable preference");

        ads.IsChecked = true;
        WaitFor(() => ads.IsEnabled && cfg.GuiItem.BlockManagedAdvertisingDomains, "Advertising setting did not save");
        trackers.IsChecked = true;
        WaitFor(() => trackers.IsEnabled && cfg.GuiItem.BlockManagedTrackingDomains, "Tracker setting did not save");
        route.IsChecked = false;
        WaitFor(() => route.IsEnabled && !cfg.GuiItem.AutoCheckConnectedRoute && basic.IsChecked == false,
            "Modules route preference did not synchronize to Basic");
        basic.IsChecked = true;
        WaitFor(() => route.IsEnabled && cfg.GuiItem.AutoCheckConnectedRoute && route.IsChecked == true,
            "Basic route preference did not synchronize back to Modules");

        shell.Close();
        Console.WriteLine("PASS Modules navigation, default/saved preferences and Basic sync in disconnected 320px RTL window");
    }
}
