using ReactiveUI.Avalonia;
using v2rayN.Desktop.Common;
using Avalonia.VisualTree;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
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
    bitmap.Save($"desktop-qa/profiles-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}.png");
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
    bitmap.Save($"desktop-qa/home-{size.Width}-{size.Height}.png");
    shell.Hide();
    Console.WriteLine($"Rendered Home shell {size}");
}

foreach (var width in new[] { 320, 640, 1180 }) {
    var view = new OptionSettingView { Width = width, Height = 640, FlowDirection = Avalonia.Media.FlowDirection.RightToLeft };
    var window = new Window { Width = width, Height = 640, Content = view };
    window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    Thread.Sleep(100); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    var port = view.FindControl<TextBox>("txtlocalPort")!;
    if (width < 620 && (Grid.GetColumn(port) != 0 || port.Bounds.Width > width)) throw new Exception("Settings input did not adapt to narrow viewport");
    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 640)); bitmap.Render(view);
    bitmap.Save($"desktop-qa/settings-{width}.png");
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
    attachCaption.Invoke(null, new object[] { box });
    box.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    var caption = box.GetVisualDescendants().OfType<Border>().Single(c => c.Name == "DicodeWindowCaption");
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
    if (box.WindowState != WindowState.Maximized) throw new Exception("Caption did not maximize");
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
foreach (var dark in new[] { false, true }) {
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
    tabs.SelectedIndex = 1;
    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    if (tabs.SelectedContent is not ScrollViewer)
        throw new Exception("Fox accounts tab is missing its scrollable content");
    foreach (var control in fox.GetVisualDescendants().OfType<TextBox>())
        if (control.Bounds.Width > width) throw new Exception("Fox input overflowed its viewport");
    using var bitmap = new RenderTargetBitmap(new PixelSize(width,500)); bitmap.Render(fox);
    bitmap.Save($"desktop-qa/fox-{width}-{(rtl ? "rtl" : "ltr")}-{(dark ? "dark" : "light")}.png");
    fox.Close(); owner.Hide(); Console.WriteLine($"Rendered Fox page {width}px / {(rtl ? "rtl" : "ltr")} / {(dark ? "dark" : "light")}");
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
    image.Render(setup); image.Save($"desktop-qa/appearance-503-{size.Width}.png");
    setup.Close();
}
