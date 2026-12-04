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
                var view = (UserControl)Activator.CreateInstance(modules, config, new CheckBox())!;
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
