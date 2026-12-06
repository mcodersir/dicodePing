using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Helper;
using ServiceLib.Manager;
using ServiceLib.Models.Entities;
using v2rayN.Desktop.Views;

internal static class DesktopModuleCapabilitySmoke
{
    public static void Verify()
    {
        var config = AppManager.Instance.Config;
        var managed = Add(EConfigType.VLESS);
        var raw = Add(EConfigType.Custom);
        config.IndexId = managed;
        config.TunModeItem.EnableTun = false;
        var applyLanguage = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Common.DesktopLiveLanguage")!
            .GetMethod("Apply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        applyLanguage.Invoke(null, ["fa"]);
        var modulesType = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Views.ConnectionModulesView")!;
        var control = (UserControl)Activator.CreateInstance(modulesType, config, new CheckBox())!;
        var size = new Size(320, 440);
        var window = new Window { Width = size.Width, Height = size.Height, FlowDirection = FlowDirection.RightToLeft, Content = control };
        window.Show(); window.Measure(size); window.Arrange(new Rect(size));
        var ad = Find<ToggleSwitch>("modulesAdBlock");
        var tracker = Find<ToggleSwitch>("modulesTrackerBlock");
        var udp = Find<ToggleSwitch>("modulesUdp443");
        var badge = Find<TextBlock>("modulesStatusAdvertising");
        var search = Find<TextBox>("modulesSearch");
        var filter = Find<ComboBox>("modulesFilter");
        var refresh = Find<Button>("modulesRefresh");
        var report = Find<Button>("modulesConnectionReport");

        Wait(() => report.Content?.ToString() == "ذخیرهٔ گزارش اتصال بدون اطلاعات شخصی");
        if (!report.IsEnabled || !report.Focusable
            || Avalonia.Automation.AutomationProperties.GetName(report) != report.Content.ToString()
            || CoreManager.Instance.IsRunning)
            throw new Exception("The private report action must be accessible while disconnected");
        applyLanguage.Invoke(null, ["en"]);
        Wait(() => report.Content?.ToString() == "Save private connection report"
            && Avalonia.Automation.AutomationProperties.GetName(report) == report.Content.ToString());
        applyLanguage.Invoke(null, ["fa"]);
        search.Text = "گزارش اتصال";
        Wait(() => report.IsEffectivelyVisible && !ad.IsEffectivelyVisible);
        search.Text = "";

        DesktopConfigStructureSmoke.Verify(window, Find<Button>("modulesConfigStructure"), search, applyLanguage, Wait);
        applyLanguage.Invoke(null, ["fa"]);

        Wait(() => ad.IsEnabled);
        var automaticStatus = Find<TextBlock>("modulesAutomaticCheckStatus");
        if (automaticStatus.Text?.Contains("اتصال فعالی وجود نداشت.") != true ||
            refresh.Content?.ToString() != "به‌روزرسانی وضعیت و سازگاری" ||
            ReferenceEquals(automaticStatus, Find<TextBlock>("modulesStatusRouteCheck")))
            throw new Exception("The last automatic check did not remain separate from the saved preference");
        var routeHistoryHeading = Find<TextBlock>("modulesRouteHistoryHeading");
        var routeHistory = Find<StackPanel>("modulesRouteHistory");
        if (routeHistoryHeading.Text != "نتیجهٔ بررسی‌های اخیر مسیر" ||
            routeHistoryHeading.FlowDirection != FlowDirection.RightToLeft ||
            Avalonia.Automation.AutomationProperties.GetHeadingLevel(routeHistoryHeading) != 3 ||
            !refresh.Focusable || routeHistory.Children.OfType<TextBlock>().Single().Text !=
                "هنوز نتیجه‌ای از بررسی مسیر ثبت نشده است.")
            throw new Exception("Persian passive route history is not accessible or lacks its honest empty state");
        applyLanguage.Invoke(null, ["en"]);
        Wait(() => routeHistoryHeading.Text == "Recent route checks" &&
            routeHistory.Children.OfType<TextBlock>().Single().Text == "No route check results yet.");
        applyLanguage.Invoke(null, ["fa"]);
        search.Text = "ردياب";
        Wait(() => tracker.IsEffectivelyVisible && !ad.IsEffectivelyVisible);
        search.Text = "";
        Wait(() => ad.IsEffectivelyVisible);
        var start = search.TranslatePoint(new Point(0, 0), window)!.Value;
        var end = search.TranslatePoint(new Point(search.Bounds.Width, 0), window)!.Value;
        if (Math.Min(start.X, end.X) < 0 || Math.Max(start.X, end.X) > size.Width + .5)
            throw new Exception("Module search overflowed the Persian 320px viewport");
        filter.SelectedIndex = 2;
        Wait(() => !ad.IsEffectivelyVisible);
        filter.SelectedIndex = 0;
        Wait(() => ad.IsEffectivelyVisible);
        ad.IsChecked = true;
        Wait(() => ad.IsEnabled && config.GuiItem.BlockManagedAdvertisingDomains);
        if (ConfigHandler.LoadConfig()?.GuiItem.BlockManagedAdvertisingDomains != true)
            throw new Exception("The Modules UI did not persist the real preference");
        if (CoreManager.Instance.IsRunning) throw new Exception("Saving a preference must not start a core");

        config.IndexId = raw;
        // The existing enablement display is stale until refreshed; the save must still recheck.
        tracker.IsChecked = true;
        Wait(() => badge.Text!.Contains("JSON") && !tracker.IsChecked.GetValueOrDefault());
        if (tracker.IsEnabled || config.GuiItem.BlockManagedTrackingDomains)
            throw new Exception("The stale managed-route UI committed a preference for an unqualified raw route");
        if (!ad.IsEnabled) throw new Exception("An existing preference must still be reversible");
        ad.IsChecked = false;
        // Persistence publishes the new revision before Change's UI continuation clears its
        // busy flag. A disabled Refresh ignores clicks; wait for the real UI command boundary.
        Wait(() => refresh.IsEnabled && !ad.IsEnabled && !config.GuiItem.BlockManagedAdvertisingDomains);

        config.IndexId = managed;
        config.TunModeItem.EnableTun = true;
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => Find<TextBlock>("modulesStatusUdp443").Text?.Contains(
            "TUN سازگار از قبل UDP/443 را مسدود می‌کند", StringComparison.Ordinal) == true);
        if (!ad.IsEnabled || !tracker.IsEnabled || udp.IsEnabled || udp.IsChecked == true ||
            config.GuiItem.BlockManagedUdp443)
            throw new Exception("Forced managed TUN policy was misrepresented as a saved switch");
        config.TunModeItem.EnableTun = false;
        DesktopManagedFilterExceptionsSmoke.Verify(window, Find<Button>("modulesFilterExceptions"), search, applyLanguage, Wait);
        window.Close();
        Console.WriteLine("PASS desktop module UI: Persian search/filter, persisted opt-in, stale raw rejection, no core restart, forced TUN state, and accessible localized offline report action");

        T Find<T>(string name) where T : Control =>
            control.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);

        static string Add(EConfigType configType)
        {
            var item = new ProfileItem
            {
                IndexId = Guid.NewGuid().ToString("N"), ConfigType = configType, CoreType = ECoreType.Xray,
                Address = "test.invalid", Port = 443, Remarks = "Offline capability smoke"
            };
            var insert = SQLiteHelper.Instance.InsertAsync(item);
            Wait(() => insert.IsCompleted);
            if (insert.GetAwaiter().GetResult() != 1) throw new Exception("Unable to seed offline module profile");
            return item.IndexId;
        }
    }

    private static void Wait(Func<bool> condition)
    {
        for (var tries = 0; tries < 150; tries++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Thread.Sleep(10);
        }
        throw new Exception("Module UI did not reach the expected state");
    }
}
