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

AppBuilder.Configure<v2rayN.Desktop.App>().WithFontByDefault().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .UseReactiveUI(_ => { }).SetupWithoutStarting();
typeof(AppManager).GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic)!
    .SetValue(AppManager.Instance, new Config { UiItem = new UIItem(), MsgUIItem = new MsgUIItem { AutoRefresh = false } });
Directory.CreateDirectory("desktop-qa");
if (args.Contains("--fox-vault"))
{
    Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-vault-ui-app-" + Guid.NewGuid()));
    if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize vault layout fixture");
    DicodePoolAndFoxSmoke.VerifyVaultRecovery();
    return;
}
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

foreach (var width in new[] { 320, 360, 480, 800, 1180 })
foreach (var rtl in new[] { false, true })
foreach (var dark in new[] { false, true })
{
    var glass = width is 360 or 1180;
    AppManager.Instance.Config.UiItem.AppearanceStyle = glass ? "glass" : "classic";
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
    list.ItemsSource = Enumerable.Range(1, 163).Select(i => new ProfileItemModel {
        RowNumber = i, Remarks = "Server " + i, Address = "example.net", ConfigType = EConfigType.VLESS
    }).ToArray();
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (list.GetVisualDescendants().OfType<ListBoxItem>().Count() >= 50)
        throw new Exception("Large list did not virtualize profile rows");
    window.Close();
    Console.WriteLine($"Rendered profile list {width}px / {(rtl ? "rtl" : "ltr")} / {(dark ? "dark" : "light")}");
}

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

// Render the actual Home control as well as the full window shell at short sizes.
Environment.SetEnvironmentVariable("DICODE_DATA_DIR", Path.Combine(Path.GetTempPath(), "dicode-layout-450-" + Guid.NewGuid()));
if (!AppManager.Instance.InitApp()) throw new Exception("Could not initialize layout fixture");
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

// Home has one glass surface, but the live classic fallback keeps its original cards.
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
    foreach (var glass in new[] { true, false })
    {
        AppManager.Instance.Config.UiItem.AppearanceStyle = glass ? "glass" : "classic";
        var dark = rtl;
        Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { Application.Current, dark ? "Dark" : "Light", dark });
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var size = new Size(width, 470);
        home.Measure(size); home.Arrange(new Rect(size));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var sections = home.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("HomeSection")).ToArray();
        var frame = home.GetVisualDescendants().OfType<Grid>().Single(g => g.Classes.Contains("HomeFrame"));
        var power = home.FindControl<Button>("btnToggleConnection")!;
        var metrics = home.FindControl<WrapPanel>("homeMetrics")!;
        if (home.Classes.Contains("DicodeGlassHome") != glass || sections.Length != 2
            || sections.Any(b => b.BorderThickness.Left != (glass ? 0 : 1)))
            throw new Exception($"Home scope/style mismatch at {width}, glass={glass}, classes={home.Classes}, sections={string.Join(',', sections.Select(b => b.BorderThickness.Left))}");
        if (frame.MaxWidth != (glass ? 912 : 1040) || power.Command is null ||
            !home.FindControl<Button>("btnSmartConnection")!.IsVisible)
            throw new Exception($"Home lost its resize, toggle or smart connection surface at {width}");
        if (glass && metrics.Children.Any(c => c.Bounds.Width <= 0 ||
            c.Bounds.Width + c.Margin.Left + c.Margin.Right > metrics.Bounds.Width + 1))
            throw new Exception($"Glass metrics overflow at {width}");
        var floatingStatus = home.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("GlassHomeStatus"));
        if (floatingStatus.IsVisible != glass || (glass && floatingStatus.Bounds.Height <= 0))
            throw new Exception($"Home connection status is clipped or in the wrong appearance at {width}");
        if (glass)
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
        if (glass && home.FindControl<TextBlock>("txtRunningServerDisplay")!.Text != model.RunningServerDisplay)
            throw new Exception("Glass Home lost live route data");
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 470));
        bitmap.Render(home);
        bitmap.Save($"desktop-qa/home-material-{width}-{(rtl ? "rtl-dark" : "ltr-light")}-{(glass ? "glass" : "classic")}.png", PngBitmapEncoderOptions.Default);
        Console.WriteLine($"PASS Home material/layout and live route: {width}px glass={glass} rtl={rtl}");
    }
    window.Close();
}

foreach (var width in new[] { 320, 640, 1180 }) {
    var view = new OptionSettingView { Width = width, Height = 640, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
    var window = new Window { Width = width, Height = 640, Content = view };
    window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    Thread.Sleep(100); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    var port = view.FindControl<TextBox>("txtlocalPort")!;
    if (width < 620 && (Grid.GetColumn(port) != 0 || port.Bounds.Width > width)) throw new Exception("Settings input did not adapt to narrow viewport");
    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 640)); bitmap.Render(view);
    bitmap.Save($"desktop-qa/settings-{width}.png", PngBitmapEncoderOptions.Default);
    window.Close(); Console.WriteLine($"Rendered responsive settings {width}px");
}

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

// The new Fox page uses the same theme controls and remains scrollable at narrow sizes.
foreach (var width in new[] { 320, 580 })
foreach (var rtl in new[] { false, true })
foreach (var dark in new[] { false, true })
foreach (var glass in new[] { false, true }) {
    AppManager.Instance.Config.UiItem.AppearanceStyle = glass ? "glass" : "classic";
    Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    ServiceLib.Resx.ResUI.Culture = new CultureInfo(rtl ? "fa-IR" : "en-US");
    var owner = new MainWindow();
    var fox = new FoxWindow(owner.ViewModel!) { Width = width, Height = 500, FlowDirection = rtl ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight };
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
    if (glass != (tabs.CornerRadius.TopLeft >= 18 && selectedPill.CornerRadius.TopLeft == 12 && !tabSeparator.IsVisible))
        throw new Exception("Fox tabs did not respect the selected appearance");
    tabs.SelectedIndex = 1;
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (tabs.SelectedContent is not ScrollViewer)
        throw new Exception("Fox accounts tab is missing its scrollable content");
    foreach (var control in fox.GetVisualDescendants().OfType<TextBox>())
        if (control.Bounds.Width > width) throw new Exception("Fox input overflowed its viewport");
    using var bitmap = new RenderTargetBitmap(new PixelSize(width,500)); bitmap.Render(fox);
    bitmap.Save($"desktop-qa/fox-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}-{(glass ? "glass" : "classic")}.png", PngBitmapEncoderOptions.Default);
    fox.Close(); owner.Hide(); Console.WriteLine($"PASS Fox tabs {width}px / RTL={rtl} / dark={dark} / glass={glass}");
}

foreach (var size in new[] { new Size(320,360), new Size(640,600) }) {
    var setup = new AppearanceSetupWindow(() => {}) { Width = size.Width, Height = size.Height };
    setup.Show(); setup.Measure(size); setup.Arrange(new Rect(size));
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (!setup.GetVisualDescendants().OfType<ComboBox>().Any()) throw new Exception("Language/theme setup controls missing");
    var complete = setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CompleteAppearanceSetup");
    var origin = complete.TranslatePoint(new Point(0,0), setup)!.Value;
    if (origin.Y < 0 || origin.Y + complete.Bounds.Height > size.Height)
        throw new Exception("First-run Continue button was clipped below the viewport");
    using var image = new RenderTargetBitmap(new PixelSize((int)size.Width,(int)size.Height));
    image.Render(setup); image.Save($"desktop-qa/appearance-503-{size.Width}.png", PngBitmapEncoderOptions.Default);
    setup.Close();
}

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

// Open the actual nested popups rather than testing only control property defaults.
foreach (var glass in new[]{ false, true })
foreach (var windowSize in new[] { new Size(320, 360), new Size(640, 480) })
{
    ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
    AppManager.Instance.Config.UiItem.AppearanceStyle = glass ? "glass" : "classic";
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
        presenter.Classes.Contains("DicodeThemeGlass") != glass)
        throw new Exception($"Theme chooser failed size, direction, or appearance at {windowSize}");
    var font = chooser.FindControl<ComboBox>("cmbCurrentFontSize")!;
    font.IsDropDownOpen = true;
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    var popup = font.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().Single();
    var list = popup.Child!.GetVisualDescendants().OfType<ScrollViewer>().Single();
    if (!popup.IsOpen || list.Viewport.Height <= 0 ||
        list.Viewport.Height > font.MaxDropDownHeight + 1 ||
        list.Extent.Height <= list.Viewport.Height ||
        font.Classes.Contains("DicodeThemeGlass") != glass)
        throw new Exception($"Font chooser did not open a bounded scrollable popup at {windowSize}: {list.Extent}, {list.Viewport}");
    font.IsDropDownOpen = false;
    flyout.Hide();
    host.Close();
    Console.WriteLine($"PASS bounded RTL theme chooser and scrollable font popup {windowSize}, glass={glass}");
}

// Exercise the actual Profiles subscription dropdown with long account labels.
{
    var app = Application.Current!;
    var palette = typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel)
        .GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!;
    app.RequestedThemeVariant = ThemeVariant.Dark;
    ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
    AppManager.Instance.Config.UiItem.AppearanceStyle = "classic";
    palette.Invoke(null, new object[] { app, "Dark", true });
    var profiles = new ProfilesView { FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
    var subs = profiles.FindControl<ComboBox>("lstGroup")!;
    var entries = Enumerable.Range(1, 21).Select(i => new ServiceLib.Models.Entities.SubItem
    {
        Remarks = $"Subscription {i} · long-test-account-label-{i:D2}@example.invalid",
    }).ToList();
    subs.ItemsSource = entries;
    subs.SelectedIndex = 5;
    var host = new Window { Width = 320, Height = 360, Content = profiles };
    host.Show();
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (subs.Classes.Contains("DicodeSelectionGlass"))
        throw new Exception("Classic subscription selector received Glass styles");
    var classicHeight = subs.MaxDropDownHeight;

    foreach (var dark in new[] { true, false })
    {
        app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        AppManager.Instance.Config.UiItem.AppearanceStyle = "glass";
        palette.Invoke(null, new object[] { app, dark ? "Dark" : "Light", dark });
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        subs.IsDropDownOpen = true;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var popup = subs.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Popup>().Single();
        var border = (Border)popup.Child!;
        var list = border.GetVisualDescendants().OfType<ScrollViewer>().Single();
        if (!subs.Classes.Contains("DicodeSelectionGlass") || !popup.IsOpen ||
            list.Extent.Height <= list.Viewport.Height || list.Viewport.Height > subs.MaxDropDownHeight + 1 ||
            subs.MaxDropDownHeight > 236 || border.Bounds.Width > subs.Bounds.Width + 2 ||
            !ReferenceEquals(border.Background, app.Resources["DicodeMenuSurface"]))
            throw new Exception($"Stock Glass subscription popup failed: dark={dark}, trigger={subs.Bounds.Size}, surface={border.Bounds.Size}, extent={list.Extent}, viewport={list.Viewport}, class={subs.Classes.Contains("DicodeSelectionGlass")}, glassBrush={ReferenceEquals(border.Background, app.Resources["DicodeMenuSurface"])}");
        if (!ReferenceEquals(subs.SelectedItem, entries[5])) throw new Exception("Subscription selection changed just by opening the popup");
        subs.IsDropDownOpen = false;
        Console.WriteLine($"PASS bounded Glass profile subscription popup, 320px, RTL, dark={dark}");
    }

    AppManager.Instance.Config.UiItem.AppearanceStyle = "classic";
    palette.Invoke(null, new object[] { app, "Dark", true });
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (subs.Classes.Contains("DicodeSelectionGlass") || subs.MaxDropDownHeight != classicHeight)
        throw new Exception("Classic subscription selector did not restore its original styling");
    host.Close();
    Console.WriteLine("PASS switching back to Classic restores the subscription picker");
}

DicodePoolAndFoxSmoke.VerifyPoolLayout();
DicodePoolAndFoxSmoke.VerifyReopenedFox();
DicodePoolAndFoxSmoke.VerifyVaultRecovery();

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
            profiles.FindControl<ComboBox>("lstGroup")!.SelectedItem = subscription;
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
    void Finish(ToggleSwitch toggle)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!toggle.IsEnabled && DateTime.UtcNow < deadline)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        if (!toggle.IsEnabled) throw new Exception("Modules setting save did not finish");
    }

    ads.IsChecked = true;
    Finish(ads);
    trackers.IsChecked = true;
    Finish(trackers);
    udp443.IsChecked = true;
    Finish(udp443);
    route.IsChecked = false;
    Finish(route);
    if (!cfg.GuiItem.BlockManagedAdvertisingDomains || !cfg.GuiItem.BlockManagedTrackingDomains ||
        !cfg.GuiItem.BlockManagedUdp443 || cfg.GuiItem.AutoCheckConnectedRoute || basic.IsChecked != false)
        throw new Exception("Modules choices were not saved or synchronized");
    basic.IsChecked = true;
    Finish(route);
    if (!cfg.GuiItem.AutoCheckConnectedRoute || route.IsChecked != true)
        throw new Exception("Basic auto-check preference did not synchronize back to Modules");
    shell.Close();
    Console.WriteLine("PASS Modules navigation, default/saved preferences and Basic sync in disconnected 320px RTL window");
}

DicodePackagingPrivacySmoke.Run();
