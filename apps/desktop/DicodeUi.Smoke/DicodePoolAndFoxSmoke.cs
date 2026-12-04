using ServiceLib.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ReactiveUI.Avalonia;
using ServiceLib.Manager;
using ServiceLib.Models;
using ServiceLib.Models.Configs;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Views;
using Avalonia.Threading;

internal static class DicodePoolAndFoxSmoke
{
    internal static void VerifyPoolLayout()
    {
        foreach (var (w,h) in new[] { (340,420), (580,450), (850,680), (1100,820) })
        foreach (var fa in new[] { false, true })
        foreach (var dark in new[] { false, true })
        {
            AppManager.Instance.Config.UiItem.CurrentLanguage = fa ? "fa" : "en";
            AppManager.Instance.Config.UiItem.AppearanceStyle = "glass";
            AppManager.Instance.Config.UiItem.CurrentTheme = dark ? "Dark" : "Light";
            ServiceLib.Resx.ResUI.Culture = new CultureInfo(fa ? "fa-IR" : "en-US");
            Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            typeof(v2rayN.Desktop.ViewModels.ThemeSettingViewModel).GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null, new object[] { Application.Current, dark ? "Dark" : "Light", dark });
            var owner = new MainWindow();
            var pool = new ServerPoolWindow(owner.ViewModel!) { Width = w, Height = h, RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
            pool.Show(); Dispatcher.UIThread.RunJobs();
            var expected = new Size(w,h);
            pool.Measure(expected); pool.Arrange(new Rect(expected)); Dispatcher.UIThread.RunJobs();
            T Find<T>(string name) where T: Control => pool.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            var sources = Find<Border>("PoolSources"); var run = Find<Border>("PoolRun");
            var report = Find<Border>("PoolReport"); var controls = Find<ScrollViewer>("PoolSettingsScroll");
            var tabs = Find<TabControl>("PoolReportTabs");
            if (tabs.Items.Count != 2 || tabs.SelectedIndex != 0 || report.Bounds.Height < 105)
                throw new Exception($"Report missing or too small at {w}x{h}: {report.Bounds}");
            if ((run.Bounds.Y > sources.Bounds.Y) != (w < 700))
                throw new Exception($"Cards did not adapt at {w}x{h}: {sources.Bounds} {run.Bounds}");
            if ((pool.FlowDirection == FlowDirection.RightToLeft) != fa)
                throw new Exception("Window flow direction did not match language");
            Rect WindowRect(Control control) {
                var p = control.TranslatePoint(default, pool)!.Value;
                var q = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), pool)!.Value;
                return new Rect(Math.Min(p.X,q.X), Math.Min(p.Y,q.Y), Math.Abs(p.X-q.X),Math.Abs(p.Y-q.Y));
            }
            foreach (var name in new[] { "PoolTarget", "PoolRounds", "PoolStart", "PoolStop", "PoolCopyLog", "PoolClearLog" }) {
                var control = Find<Control>(name);
                var bounds = WindowRect(control);
                if (bounds.Width < 30 || bounds.X < 0 || bounds.Right > w ||
                    AutomationProperties.GetName(control) is not { Length: > 0 })
                    throw new Exception($"Clipped or inaccessible {name} at {w}: {bounds}");
            }
            foreach (var name in new[] { "PoolStart", "PoolStop" }) {
                var bounds = WindowRect(Find<Button>(name));
                if (bounds.Y < 0 || bounds.Bottom > WindowRect(controls).Top)
                    throw new Exception($"Pinned action {name} is not visible above settings at {w}x{h}: {bounds}");
            }
            if (w == 340 && controls.Extent.Height <= controls.Viewport.Height)
                throw new Exception("Top controls are expected to remain reachable by vertical scrolling");
            controls.Offset = new Vector(0, Math.Max(0, controls.Extent.Height - controls.Viewport.Height));
            Dispatcher.UIThread.RunJobs();
            if (WindowRect(Find<Button>("PoolStart")).Bottom > WindowRect(controls).Bottom + 1)
                throw new Exception("Scroll to bottom did not make Start accessible");
            var logs = Find<ListBox>("PoolLiveLog");
            var lines = (ObservableCollection<string>)logs.ItemsSource!;
            lines.Add("12:33:44 · a test report record");
            if (!Find<Button>("PoolCopyLog").IsEnabled || !Find<Button>("PoolClearLog").IsEnabled)
                throw new Exception("Report actions did not become available");
            Find<Button>("PoolClearLog").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (lines.Count != 0 || Find<Button>("PoolCopyLog").IsEnabled) throw new Exception("Report clear failed");
            tabs.SelectedIndex = 1; Dispatcher.UIThread.RunJobs();
            if (Find<ListBox>("PoolSavedServers").Bounds.Height < 32)
                throw new Exception("Saved server tab failed to lay out");
            tabs.SelectedIndex = 0; controls.Offset = default; Dispatcher.UIThread.RunJobs();
            if (fa && dark) {
                using var bitmap = new RenderTargetBitmap(new PixelSize(w,h));
                bitmap.Render(pool);
                bitmap.Save($"desktop-qa/pool-{w}x{h}.png", PngBitmapEncoderOptions.Default);
            }
            Console.WriteLine($"PASS Server Pool {w}x{h}, RTL={fa}, dark={dark}, report height {report.Bounds.Height}, settings viewport {controls.Viewport.Height} of {controls.Extent.Height}");
            pool.Hide(); owner.Hide();
        }


    }

    internal static void VerifyVaultRecovery()
    {
        var oldData = Environment.GetEnvironmentVariable("DICODE_DATA_DIR");
        var oldCulture = ServiceLib.Resx.ResUI.Culture;
        var folder = Path.Combine(Path.GetTempPath(), "dicode-fox-recovery-ui-" + Guid.NewGuid().ToString("N"));
        MainWindow? owner = null;
        FoxWindow? fox = null;
        try
        {
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", folder);
            ServiceLib.Resx.ResUI.Culture = new CultureInfo("fa-IR");
            Directory.CreateDirectory(FoxAccounts.Folder);
            var active = Path.Combine(FoxAccounts.Folder, "accounts.enc");
            byte[] original = [0x7f, 0x11, 0x22];
            File.WriteAllBytes(active, original);
            owner = new MainWindow();
            fox = new FoxWindow(owner.ViewModel!) { Width = 320, Height = 460 };
            fox.Show();
            Dispatcher.UIThread.RunJobs();
            var tabs = fox.GetVisualDescendants().OfType<TabControl>().Single();
            Button Find(string name) => fox.GetVisualDescendants().OfType<Button>().Single(x => x.Name == name);
            void Click(string name)
            {
                Find(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            if (tabs.SelectedIndex != 1 || !Find("FoxVaultRecover").IsEffectivelyVisible ||
                Find("FoxVaultConfirm").IsEffectivelyVisible || Find("FoxBrowserLogin").IsEffectivelyVisible)
                throw new Exception("Recovery not shown as the first available account action");
            Click("FoxVaultRecover");
            if (!Find("FoxVaultConfirm").IsEffectivelyVisible || !File.ReadAllBytes(active).SequenceEqual(original))
                throw new Exception("An unconfirmed recovery touched the existing file");
            Click("FoxVaultCancel");
            if (!Find("FoxVaultRecover").IsEffectivelyVisible ||
                Directory.EnumerateFiles(FoxAccounts.Folder, "accounts.unreadable-*.enc").Any())
                throw new Exception("Cancellation archived the existing file");
            Click("FoxVaultRecover");
            Click("FoxVaultConfirm");
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (!Find("FoxBrowserLogin").IsEffectivelyVisible && DateTime.UtcNow < deadline)
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(20);
            }
            var backup = Directory.EnumerateFiles(FoxAccounts.Folder, "accounts.unreadable-*.enc").Single();
            if (File.Exists(active) || !File.ReadAllBytes(backup).SequenceEqual(original) ||
                !Find("FoxBrowserLogin").IsEffectivelyVisible || Find("FoxVaultRecover").IsEffectivelyVisible)
                throw new Exception("Confirmed recovery did not preserve the old bytes and restore sign-in");
            Console.WriteLine("PASS Fox vault recovery 320px RTL: visible repair, confirmation, cancel, preserved bytes, restored sign-in");
        }
        finally
        {
            fox?.Close();
            owner?.Hide();
            Dispatcher.UIThread.RunJobs();
            ServiceLib.Resx.ResUI.Culture = oldCulture;
            Environment.SetEnvironmentVariable("DICODE_DATA_DIR", oldData);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private static void VerifyAutomaticWarpCard()
    {
        var calls = 0;
        var enabled = false;
        void Set(bool value) { calls++; enabled = value; }
        if (FoxAutomaticWarpCard.Build(false, true, FoxEntryPresentation.ConnectedWarp, Set).IsVisible)
            throw new Exception("Unavailable WARP capability must never expose an active control");
        var card = (Border)FoxAutomaticWarpCard.Build(true, false, FoxEntryPresentation.TryingWarp, Set);
        var panel = (StackPanel)card.Child!;
        var toggle = panel.Children.OfType<ToggleSwitch>().Single();
        if (toggle.IsChecked != false || calls != 0 || !panel.Children.OfType<TextBlock>().Any(x => x.Name == "FoxAutomaticWarpStatus" && x.IsVisible))
            throw new Exception("WARP card did not render preference and independent route state");
        toggle.IsChecked = true;
        if (!enabled || calls != 1) throw new Exception("WARP card toggle must update the next connection exactly once");
    }

    internal static void VerifyReopenedFox()
    {
        VerifyAutomaticWarpCard();
        AppManager.Instance.Config.UiItem.CurrentLanguage = "en";
        ServiceLib.Resx.ResUI.Culture = new CultureInfo("en-US");
        var first = new FoxAccount();
        var connected = new FoxAccount();
        first.State["email"] = "first@example.invalid";
        connected.State["email"] = "active@example.invalid";
        Task.Run(async () => {
            await FoxAccounts.SaveAsync(first, create: true);
            await FoxAccounts.SaveAsync(connected, create: true);
        }).GetAwaiter().GetResult();

        var runtimeOwner = new MainWindow();
        var core = CoreManager.Instance;
        FieldInfo CoreField(string name) =>
            typeof(CoreManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception($"Core fixture field {name} was not found");
        using var fixtureProcess = new ProcessService(OperatingSystem.IsWindows() ? "ping.exe" : "/bin/sleep",
            OperatingSystem.IsWindows() ? "-n 60 127.0.0.1" : "60",
            Path.GetTempPath(), false, false, null, null);
        Task.Run(() => fixtureProcess.StartAsync()).WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
        CoreField("_processService").SetValue(core, fixtureProcess);
        CoreField("_chainReady").SetValue(core, true);
        CoreField("_activeFoxAccountId").SetValue(core, connected.Id);
        try {
            for(var i=0; i<2; ++i) {
                var fox = new FoxWindow(runtimeOwner.ViewModel!) { Width = 430, Height = 470 };
                fox.Show(); Dispatcher.UIThread.RunJobs();
                var foxTabs = fox.GetVisualDescendants().OfType<TabControl>().Single();
                var accountTabScroll = (ScrollViewer)((TabItem)foxTabs.Items[1]!).Content!;
                var selector = ((StackPanel)accountTabScroll.Content!).Children.OfType<ComboBox>().Single(x => x.Name == "FoxAccountSelector");
                var label = fox.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Name == "FoxConnectionLabel");
                if ((selector.SelectedItem as FoxAccount)?.Id != connected.Id ||
                    label.Text != "Connected · Disconnect" || !label.IsEffectivelyVisible)
                    throw new Exception($"Fox open #{i+1} did not reflect the connected second account: {label.Text}");
                if (i == 0) {
                    selector.SelectedItem = selector.Items.OfType<FoxAccount>().Single(x => x.Id == first.Id);
                    Dispatcher.UIThread.RunJobs();
                    if (label.Text != "Connect to Fox") throw new Exception("Inactive account incorrectly showed Connected");
                } else {
                    // With a non-Fox core running, a missing Fox identity must never be treated as connected.
                    CoreField("_activeFoxAccountId").SetValue(core, null);
                    selector.SelectedItem = selector.Items.OfType<FoxAccount>().Single(x => x.Id == first.Id);
                    Dispatcher.UIThread.RunJobs();
                    if (label.Text != "Connect to Fox") throw new Exception("Non-Fox core incorrectly showed Connected");
                }
                fox.Close(); Dispatcher.UIThread.RunJobs();
            }
            Console.WriteLine("PASS Fox close/reopen reflects the running second account, and inactive/non-Fox sessions stay Connect");
        } finally {
            CoreField("_chainReady").SetValue(core, false);
            CoreField("_processService").SetValue(core, null);
            CoreField("_activeFoxAccountId").SetValue(core, null);
            Task.Run(() => fixtureProcess.StopAsync()).WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            runtimeOwner.Hide();
        }
    }
}
