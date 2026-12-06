using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ServiceLib;
using ServiceLib.Common;
using ServiceLib.Enums;
using ServiceLib.Handler;
using ServiceLib.Helper;
using ServiceLib.Manager;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using System.Globalization;
using v2rayN.Desktop.Views;

internal static class DesktopSmartEnginePreviewSmoke
{
    internal static void Verify()
    {
        var config = AppManager.Instance.Config;
        var managed = AddFixture(EConfigType.VLESS);
        var raw = AddFixture(EConfigType.Custom);
        config.IndexId = managed;
        config.TunModeItem.EnableTun = false;
        config.GuiItem.BlockManagedAdvertisingDomains = false;
        config.GuiItem.BlockManagedTrackingDomains = true;
        config.GuiItem.AutoCheckConnectedRoute = true;
        config.GuiItem.BlockManagedUdp443 = false;
        var seed = ConfigHandler.SaveConfig(config);
        Wait(() => seed.IsCompleted);
        if (seed.GetAwaiter().GetResult() != 0) throw new Exception("Could not save Smart Engine fixture");
        var path = Utils.GetConfigPath(Global.ConfigFileName);
        var before = File.ReadAllBytes(path);
        var previousCulture = ResUI.Culture;
        try
        {
            foreach (var fa in new[] { true, false })
            {
                ResUI.Culture = new CultureInfo(fa ? "fa-IR" : "en-US");
                config.IndexId = managed;
                var modules = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Views.ConnectionModulesView")!;
                var view = (UserControl)Activator.CreateInstance(modules, config, new CheckBox(), new TextBlock())!;
                var size = new Size(320, 500);
                var window = new Window
                {
                    Width = size.Width, Height = size.Height, Content = view,
                    FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                };
                window.Show(); window.Measure(size); window.Arrange(new Rect(size));
                try
                {
                    var selector = Find<ComboBox>("modulesSmartProfile");
                    var entries = selector.ItemsSource!.Cast<string>().ToArray();
                    var expected = fa ? new[] { "کارایی", "متعادل", "امنیت", "پایداری", "سفارشی" }
                        : new[] { "Performance", "Balanced", "Security", "Stability", "Custom" };
                    if (!entries.SequenceEqual(expected) || selector.SelectedIndex != 4 ||
                        string.IsNullOrWhiteSpace(AutomationProperties.GetName(selector)))
                        throw new Exception("Smart Engine accessible, bilingual selector did not start in Custom");

                    var start = selector.TranslatePoint(new Point(0, 0), window)!.Value;
                    var end = selector.TranslatePoint(new Point(selector.Bounds.Width, 0), window)!.Value;
                    if (Math.Min(start.X, end.X) < 0 || Math.Max(start.X, end.X) > size.Width + .5)
                        throw new Exception("Smart Engine selector overflowed the narrow viewport");

                    selector.SelectedIndex = 0;
                    Wait(() => Row("RouteCheck").Contains(fa ? "پیشنهاد: خاموش" : "Suggested: Off"));
                    selector.SelectedIndex = 1;
                    Wait(() => Row("Advertising").Contains(fa ? "پیشنهاد: روشن" : "Suggested: On"));
                    selector.SelectedIndex = 2;
                    Wait(() => Row("Tracking").Contains(fa ? "از قبل مطابق پیشنهاد است" : "Already matches suggestion"));
                    selector.SelectedIndex = 3;
                    Wait(() => Row("RouteCheck").Contains(fa ? "از قبل مطابق پیشنهاد است" : "Already matches suggestion"));
                    selector.SelectedIndex = 4;
                    Wait(() => Row("Udp443").Contains(fa ? "بدون تغییر" : "Keep current preference"));

                    config.IndexId = raw;
                    selector.SelectedIndex = 2;
                    Find<Button>("modulesRefresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Wait(() => Row("Advertising").Contains("JSON"));
                    if (!Row("Advertising").Contains(fa ? "پیشنهاد در دسترس نیست" : "Suggestion unavailable"))
                        throw new Exception("A raw JSON route appeared eligible for a Smart Engine suggestion");

                    if (config.GuiItem.BlockManagedAdvertisingDomains || !config.GuiItem.BlockManagedTrackingDomains ||
                        !config.GuiItem.AutoCheckConnectedRoute || config.GuiItem.BlockManagedUdp443 ||
                        CoreManager.Instance.IsRunning || !before.SequenceEqual(File.ReadAllBytes(path)))
                        throw new Exception("Read-only profile selection mutated preferences, file or runtime");

                    T Find<T>(string name) where T : Control =>
                        view.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
                    string Row(string name) => Find<TextBlock>("modulesSmart" + name).Text ?? "";
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            ResUI.Culture = previousCulture;
            config.IndexId = managed;
        }
        Console.WriteLine("PASS Smart Engine preview: both languages at 320px, four presets, Custom, raw refusal, unchanged settings and core");
        VerifyExplicitApply(managed, raw, path);
    }

    private static void VerifyExplicitApply(string managed, string raw, string path)
    {
        var config = AppManager.Instance.Config;
        config.IndexId = managed;
        var previousCulture = ResUI.Culture;
        ResUI.Culture = new CultureInfo("en-US");
        var modules = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Views.ConnectionModulesView")!;
        var view = (UserControl)Activator.CreateInstance(modules, config, new CheckBox(), new TextBlock())!;
        var size = new Size(320, 500);
        var window = new Window { Width = size.Width, Height = size.Height, Content = view };
        T Find<T>(string name) where T : Control =>
            view.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
        try
        {
            window.Show(); window.Measure(size); window.Arrange(new Rect(size));
            var selector = Find<ComboBox>("modulesSmartProfile");
            var review = Find<Button>("modulesSmartReview");
            var cancel = Find<Button>("modulesSmartCancel");
            var apply = Find<Button>("modulesSmartApply");
            var result = Find<TextBlock>("modulesSmartResult");
            var expected = config.GuiItem.ReadModulePreferences();
            var before = File.ReadAllBytes(path);
            if (review.IsEnabled || apply.IsEnabled || apply.IsVisible ||
                new[] { review, apply, cancel }.Any(b => string.IsNullOrEmpty(AutomationProperties.GetName(b))))
                throw new Exception("Custom must not offer an unlabelled or enabled Smart Engine confirmation");

            selector.SelectedIndex = 2;  // Security, which proposes enabling ads.
            Wait(() => review.IsEnabled);
            if (!ReferenceEquals(expected, config.GuiItem.ReadModulePreferences()) ||
                !before.SequenceEqual(File.ReadAllBytes(path)) || apply.IsVisible)
                throw new Exception("Choosing a preset wrote preferences or exposed confirmation before review");
            BeginReview();
            if (!ReferenceEquals(expected, config.GuiItem.ReadModulePreferences()) ||
                !before.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("Review wrote preferences before confirmation");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => review.IsEnabled && !apply.IsVisible && (result.Text ?? "").Contains("nothing was saved"));
            if (!ReferenceEquals(expected, config.GuiItem.ReadModulePreferences()) ||
                !before.SequenceEqual(File.ReadAllBytes(path)) || CoreManager.Instance.IsRunning)
                throw new Exception("Cancelling the actual review changed settings or the running core");

            BeginReview();
            config.IndexId = raw;       // Change the underlying route after rendering the plan.
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => result.IsVisible && (result.Text ?? "").Contains("route or preferences changed"));
            if (apply.IsEnabled || !before.SequenceEqual(File.ReadAllBytes(path)) ||
                !ReferenceEquals(expected, config.GuiItem.ReadModulePreferences()))
                throw new Exception("A stale plan was saved to an incompatible route");

            config.IndexId = managed;
            Find<Button>("modulesRefresh").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => review.IsEnabled);
            BeginReview();
            config.GuiItem.BlockManagedUdp443 = true; // Another surface updates an unrelated setting.
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => result.IsVisible && (result.Text ?? "").Contains("route or preferences changed"));
            if (config.GuiItem.BlockManagedAdvertisingDomains || !before.SequenceEqual(File.ReadAllBytes(path)))
                throw new Exception("A superseded preference revision was accepted");

            Wait(() => review.IsEnabled);
            BeginReview();
            var priorRevision = config.GuiItem.ReadModulePreferences().Values;
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => result.IsVisible && (result.Text ?? "").Contains("Suggestions saved"));
            var reloaded = System.Text.Json.JsonSerializer.Deserialize<ServiceLib.Models.Configs.Config>(File.ReadAllText(path))!;
            if (!reloaded.GuiItem.BlockManagedAdvertisingDomains || !reloaded.GuiItem.BlockManagedTrackingDomains ||
                !reloaded.GuiItem.AutoCheckConnectedRoute || !reloaded.GuiItem.BlockManagedUdp443 ||
                !config.GuiItem.ReadModulePreferences().Values.Advertising || apply.IsEnabled || CoreManager.Instance.IsRunning)
                throw new Exception("Confirmed suggestions did not persist safely or affected the running core");
            var undo = Find<Button>("modulesUndo");
            if (!undo.IsEnabled) throw new Exception("The saved revision cannot be undone");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(() => result.IsVisible && (result.Text ?? "").Contains("Last change undone"));
            reloaded = System.Text.Json.JsonSerializer.Deserialize<ServiceLib.Models.Configs.Config>(File.ReadAllText(path))!;
            if (reloaded.GuiItem.ReadModulePreferences().Values != priorRevision ||
                config.GuiItem.ReadModulePreferences().Values != priorRevision || undo.IsEnabled || CoreManager.Instance.IsRunning)
                throw new Exception("Undo failed to restore the prior choices without a reconnect");

            void BeginReview()
            {
                review.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Wait(() => apply.IsVisible && apply.IsEnabled && cancel.IsVisible && cancel.IsEnabled && !review.IsVisible &&
                    !selector.IsEnabled && (Find<TextBlock>("modulesSmartSummary").Text ?? "").Contains("Nothing has been saved yet"));
            }
        }
        finally
        {
            ResUI.Culture = previousCulture;
            window.Close();
        }
        Console.WriteLine("PASS Smart Engine explicit review: Custom no-op, real cancel without a write, raw/stale refusal, re-confirmation, persisted module preferences and exact revision Undo");
    }

    private static string AddFixture(EConfigType type)
    {
        var item = new ProfileItem
        {
            IndexId = Guid.NewGuid().ToString("N"), ConfigType = type, CoreType = ECoreType.Xray,
            Address = "test.invalid", Port = 443, Remarks = "Offline Smart Engine fixture"
        };
        var insert = SQLiteHelper.Instance.InsertAsync(item);
        Wait(() => insert.IsCompleted);
        if (insert.GetAwaiter().GetResult() != 1) throw new Exception("Could not seed Smart Engine route fixture");
        return item.IndexId;
    }

    private static void Wait(Func<bool> condition)
    {
        for (var tries = 0; tries < 150; tries++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Thread.Sleep(10);
        }
        throw new Exception("Smart Engine preview did not reach the expected state");
    }
}
