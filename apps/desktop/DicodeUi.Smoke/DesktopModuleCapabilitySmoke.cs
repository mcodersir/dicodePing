using Avalonia;
using Avalonia.Automation;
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
using ServiceLib.Services;
using v2rayN.Desktop.Views;

internal static class DesktopModuleCapabilitySmoke
{
    public static void Verify()
    {
        var config = AppManager.Instance.Config;
        var managed = Add(EConfigType.VLESS);
        var raw = Add(EConfigType.Custom);
        var automatic = Add(EConfigType.VLESS, null, "{}");
        config.IndexId = managed;
        config.TunModeItem.EnableTun = false;
        var applyLanguage = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Common.DesktopLiveLanguage")!
            .GetMethod("Apply", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        applyLanguage.Invoke(null, ["fa"]);
        var modulesType = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Views.ConnectionModulesView")!;
        var basic = new CheckBox();
        var basicDetails = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var control = (UserControl)Activator.CreateInstance(modulesType, config, basic, basicDetails)!;
        var refreshBasic = modulesType.GetMethod("RefreshForBasicSettingsAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var size = new Size(320, 540);
        var layout = new DockPanel();
        var basicSettings = new StackPanel { Children = { basic, basicDetails } };
        DockPanel.SetDock(basicSettings, Dock.Top);
        layout.Children.Add(basicSettings);
        layout.Children.Add(control);
        var window = new Window { Width = size.Width, Height = size.Height, FlowDirection = FlowDirection.RightToLeft, Content = layout };
        window.Show(); window.Measure(size); window.Arrange(new Rect(size));
        var ad = Find<ToggleSwitch>("modulesAdBlock");
        var tracker = Find<ToggleSwitch>("modulesTrackerBlock");
        var udp = Find<ToggleSwitch>("modulesUdp443");
        var badge = Find<TextBlock>("modulesStatusAdvertising");
        var search = Find<TextBox>("modulesSearch");
        var filter = Find<ComboBox>("modulesFilter");
        var refresh = Find<Button>("modulesRefresh");
        var report = Find<Button>("modulesConnectionReport");
        var routeCheck = Find<ToggleSwitch>("modulesRouteCheck");
        var trackerDetails = Find<TextBlock>("modulesStatusTracking");
        var udpDetails = Find<TextBlock>("modulesStatusUdp443");
        Wait(() => udpDetails.Text?.Contains("در آخرین به‌روزرسانی وضعیت: وضعیت قانون UDP/443 برنامه تأیید نشد") == true);
        Wait(() => trackerDetails.Text?.Contains("در آخرین به‌روزرسانی وضعیت: وضعیت قانون ردیاب تأیید نشد") == true);
        Wait(() => badge.Text?.Contains("در آخرین به‌روزرسانی وضعیت: وضعیت قانون تبلیغات تأیید نشد") == true);
        if (CoreManager.Instance.ReadManagedFilterStartup() != default)
            throw new Exception("A stopped core must not present managed filter rule evidence");

        var baseline = config.GuiItem.ReadModulePreferences().Values;
        if (baseline.RouteCheck) throw new Exception("Controlled initial automatic route check is already enabled");
        var session = CoreManager.Instance.SessionId;
        var routeBadge = Find<TextBlock>("modulesStatusRouteCheck");
        Wait(() => basic.IsEnabled && routeCheck.IsEnabled &&
            basicDetails.Text?.Contains("اکنون مسیر آماده‌ای برای سنجش تأیید نشده") == true &&
            routeBadge.Text?.Contains("اکنون مسیر آماده‌ای برای سنجش تأیید نشده") == true);
        applyLanguage.Invoke(null, ["en"]);
        Wait(() => basicDetails.Text?.Contains("no ready route for measurement is confirmed now") == true &&
            routeBadge.Text?.Contains("Available for the next compatible connection") == true);
        applyLanguage.Invoke(null, ["fa"]);
        config.IndexId = raw;
        // A click on a once-valid checkbox must still be rejected if the selection just changed.
        basic.IsChecked = true;
        Wait(() => !basic.IsEnabled && !routeCheck.IsEnabled && basic.IsChecked != true &&
            routeCheck.IsChecked != true && basicDetails.Text?.Contains("JSON") == true);
        if (config.GuiItem.ReadModulePreferences().Values != baseline ||
            AutomationProperties.GetName(basic) != "سنجش خودکار تأخیر پس از اتصال" ||
            AutomationProperties.GetHelpText(basic) != basicDetails.Text ||
            basicDetails.Text?.Contains("موقعیت IP بررسی نمی‌شود") != true)
            throw new Exception("The Persian Basic settings control did not explain or reject an unsupported route");
        applyLanguage.Invoke(null, ["en"]);
        Wait(() => AutomationProperties.GetName(basic) == "Automatically check latency after connecting" &&
            basicDetails.Text?.Contains("Imported JSON") == true &&
            basicDetails.Text.Contains("Does not look up IP location") &&
            trackerDetails.Text?.Contains("At last refresh: The tracking rule was unverified") == true &&
            badge.Text?.Contains("At last refresh: The advertising rule was unverified") == true &&
            udpDetails.Text?.Contains("At last refresh: The app's UDP/443 rule was unverified") == true);
        applyLanguage.Invoke(null, ["fa"]);

        config.IndexId = managed;
        var openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basic.IsEnabled && routeCheck.IsEnabled);
        openedBasic.GetAwaiter().GetResult();
        basic.IsChecked = true;
        Wait(() => basic.IsEnabled && routeCheck.IsEnabled && routeCheck.IsChecked == true);
        var persisted = ConfigHandler.LoadConfig()?.GuiItem.ReadModulePreferences().Values;
        if (persisted != (baseline with { RouteCheck = true }))
            throw new Exception("Basic settings must change only the saved automatic route check preference");

        config.IndexId = raw;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basicDetails.Text?.Contains("JSON") == true);
        openedBasic.GetAwaiter().GetResult();
        if (!basic.IsEnabled || !routeCheck.IsEnabled || basic.IsChecked != true || routeCheck.IsChecked != true)
            throw new Exception("Basic and Modules must let users turn off a saved preference on an unsupported route");
        basic.IsChecked = false;
        Wait(() => !basic.IsEnabled && !routeCheck.IsEnabled && routeCheck.IsChecked != true &&
            ConfigHandler.LoadConfig()?.GuiItem.ReadModulePreferences().Values == baseline);
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != session ||
            ConnectionHandler.ReadAutomaticRouteCheckStatus() != AutomaticRouteCheckStatus.NoActiveConnection)
            throw new Exception("Basic settings refresh or save must not start a connection or a measurement");
        config.IndexId = managed;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basic.IsEnabled && routeCheck.IsEnabled);
        openedBasic.GetAwaiter().GetResult();
        Console.WriteLine("PASS Basic and Modules share route-check compatibility, localization, and reversible opt-in without reconnect");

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

        DesktopPrivateReportSmoke.Verify(window, report, Wait);
        search.Text = "وضعیت محلی هسته";
        var inspectCore = Find<Button>("modulesInspectPrimaryLifecycle");
        var localCoreStatus = Find<TextBlock>("modulesPrimaryLifecycleStatus");
        Wait(() => inspectCore.IsEffectivelyVisible && inspectCore.IsEnabled && !ad.IsEffectivelyVisible);
        if (localCoreStatus.IsVisible) throw new Exception("Inspecting local core state must be explicit");
        inspectCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => localCoreStatus.IsVisible && localCoreStatus.Text?.Contains("وضعیت شروع یا خروجی") == true);
        applyLanguage.Invoke(null, ["en"]);
        inspectCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => localCoreStatus.Text == "There is no active startup or recorded exit to show.");
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != session ||
            config.GuiItem.ReadModulePreferences().Values != baseline ||
            DesktopModuleManager.Instance.ReadHealth().Any(x => x.Module == DesktopConnectionModule.CoreHealthMonitor))
            throw new Exception("The local core status button must not start a check, connection or preference write");
        Console.WriteLine("PASS actual local core status button is explicit, offline, searchable and bilingual");
        search.Text = "";

        var troubleshoot = Find<Button>("modulesTroubleshooterInspect");
        var troubleshootingRoute = Find<TextBlock>("modulesTroubleshooterRoute");
        var troubleshootingProcess = Find<TextBlock>("modulesTroubleshooterProcess");
        if (troubleshootingRoute.IsVisible || troubleshootingProcess.IsVisible)
            throw new Exception("Troubleshooter results need an explicit action");
        search.Text = "local connection troubleshooter";
        Wait(() => troubleshoot.IsEffectivelyVisible && troubleshoot.IsEnabled && !ad.IsEffectivelyVisible);
        troubleshoot.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => troubleshootingRoute.Text?.Contains("not confirm that they are applied to the active connection") == true &&
            troubleshootingProcess.Text?.Contains("no active startup or recorded exit") == true);
        config.IndexId = raw;
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => badge.Text?.Contains("Imported JSON") == true);
        troubleshoot.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => troubleshootingRoute.Text?.Contains("Built-in filters leave it unchanged") == true);
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != session ||
            config.GuiItem.ReadModulePreferences().Values != baseline ||
            DesktopModuleManager.Instance.ReadHealth().Any(x => x.Module == DesktopConnectionModule.Troubleshooter))
            throw new Exception("Troubleshooting must not start a check, connection or preference write");
        config.IndexId = managed;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basic.IsEnabled && routeCheck.IsEnabled);
        openedBasic.GetAwaiter().GetResult();
        search.Text = "";
        Console.WriteLine("PASS actual offline Troubleshooter distinguishes next route and core state, leaving imported JSON and connection unchanged");

        var smartCore = Find<Button>("modulesInspectSmartCore");
        var smartCoreStatus = Find<TextBlock>("modulesSmartCoreStatus");
        search.Text = "smart core selection";
        Wait(() => smartCore.IsEffectivelyVisible && smartCore.IsEnabled && !ad.IsEffectivelyVisible);
        if (smartCoreStatus.IsVisible) throw new Exception("Core selection needs explicit inspection");
        smartCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => smartCoreStatus.Text?.Contains("explicit core selected on this profile") == true);
        config.IndexId = automatic;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basic.IsEnabled);
        openedBasic.GetAwaiter().GetResult();
        smartCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => smartCoreStatus.Text?.Contains("Xray-specific transport or socket option") == true);
        // Keep the selected ID and the existing Modules capability cache. Change the actual
        // SQLite profile through the AppManager lookup without a general Modules refresh.
        var fetchSameId = AppManager.Instance.GetProfileItem(automatic);
        Wait(() => fetchSameId.IsCompleted);
        var sameId = fetchSameId.GetAwaiter().GetResult() ?? throw new Exception("Missing fixture profile");
        sameId.CoreType = ECoreType.sing_box;
        var updateSameId = SQLiteHelper.Instance.UpdateAsync(sameId);
        Wait(() => updateSameId.IsCompleted);
        if (updateSameId.GetAwaiter().GetResult() != 1 || config.IndexId != automatic)
            throw new Exception("The same selected test profile could not be edited in place");
        smartCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => smartCoreStatus.Text?.Contains("Expected core at check: sing-box.") == true &&
            smartCoreStatus.Text.Contains("explicit core selected on this profile"));
        config.IndexId = raw;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted);
        openedBasic.GetAwaiter().GetResult();
        smartCore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => smartCoreStatus.Text?.Contains("Imported JSON") == true &&
            smartCoreStatus.Text?.Contains("Expected core at check") == false);
        if (CoreManager.Instance.IsRunning || CoreManager.Instance.SessionId != session ||
            config.GuiItem.ReadModulePreferences().Values != baseline)
            throw new Exception("Smart core inspection must not change the connection, profile or preferences");
        config.IndexId = managed;
        openedBasic = (Task)refreshBasic.Invoke(control, null)!;
        Wait(() => openedBasic.IsCompleted && basic.IsEnabled);
        openedBasic.GetAwaiter().GetResult();
        search.Text = "";
        Console.WriteLine("PASS actual desktop Smart Core refreshes same-ID profile edits and keeps imported JSON out of scope");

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
        var clearRouteHistory = Find<Button>("modulesClearRouteHistory");
        if (routeHistoryHeading.Text != "نتیجهٔ بررسی‌های اخیر مسیر" ||
            routeHistoryHeading.FlowDirection != FlowDirection.RightToLeft ||
            Avalonia.Automation.AutomationProperties.GetHeadingLevel(routeHistoryHeading) != 3 ||
            !refresh.Focusable || clearRouteHistory.IsEnabled || clearRouteHistory.Content?.ToString() != "پاک‌کردن تاریخچه" ||
            routeHistory.Children.OfType<TextBlock>().Single().Text !=
                "هنوز نتیجه‌ای از بررسی مسیر ثبت نشده است.")
            throw new Exception("Persian passive route history is not accessible or lacks its honest empty state");
        applyLanguage.Invoke(null, ["en"]);
        Wait(() => routeHistoryHeading.Text == "Recent route checks" &&
            !clearRouteHistory.IsEnabled && clearRouteHistory.Content?.ToString() == "Clear check history" &&
            routeHistory.Children.OfType<TextBlock>().Single().Text == "No route check results yet.");
        Wait(() => AutomationProperties.GetName(clearRouteHistory) == "Clear check history");
        var moduleManager = DesktopModuleManager.Instance;
        var existingMeasure = typeof(DesktopModuleManager).GetMethod("RunAutomaticCheckAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.MakeGenericMethod(typeof(int));
        Func<CancellationToken, Task<int>> result = _ => Task.FromResult(117);
        Func<int, int?> elapsed = ms => ms;
        var existingOutcome = (Task<int>)existingMeasure.Invoke(moduleManager,
            [1L, true, result, elapsed, -1, CancellationToken.None, null, null])!;
        Wait(() => existingOutcome.IsCompleted);
        if (existingOutcome.GetAwaiter().GetResult() != 117)
            throw new Exception("Controlled pre-existing route check did not produce its result");
        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => clearRouteHistory.IsEnabled &&
            routeHistory.Children.OfType<TextBlock>().Single().Text == "Configured check response time: 117 ms");
        search.Text = "connection quality history";
        Wait(() => clearRouteHistory.IsEffectivelyVisible && !tracker.IsEffectivelyVisible);
        clearRouteHistory.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Wait(() => !clearRouteHistory.IsEnabled &&
            routeHistory.Children.OfType<TextBlock>().Single().Text == "No route check results yet.");
        if (moduleManager.ReadRecentRouteChecks().Count != 0 || CoreManager.Instance.SessionId != session ||
            config.GuiItem.ReadModulePreferences().Values != baseline)
            throw new Exception("Clearing the visible history must clear its manager projection only");
        Console.WriteLine("PASS actual history refresh and Clear remove local results without starting another check");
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

        static string Add(EConfigType configType, ECoreType? core = ECoreType.Xray, string finalMask = "")
        {
            var item = new ProfileItem
            {
                IndexId = Guid.NewGuid().ToString("N"), ConfigType = configType, CoreType = core, Finalmask = finalMask,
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
