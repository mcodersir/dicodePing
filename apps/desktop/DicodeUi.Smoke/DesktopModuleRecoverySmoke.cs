using Avalonia;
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
using ServiceLib.Models.Configs;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using System.Globalization;
using System.Text.Json;
using v2rayN.Desktop.Views;

internal static class DesktopModuleRecoverySmoke
{
    internal static void Verify()
    {
        var config = AppManager.Instance.Config;
        var oldCulture = ResUI.Culture;
        var managed = Add(EConfigType.VLESS);
        var imported = Add(EConfigType.Custom);
        config.IndexId = managed;
        config.TunModeItem.EnableTun = false;
        config.GuiItem.BlockManagedAdvertisingDomains = true;
        config.GuiItem.BlockManagedTrackingDomains = true;
        ResUI.Culture = new CultureInfo("fa-IR");
        var type = typeof(MainWindow).Assembly.GetType("v2rayN.Desktop.Views.ConnectionModulesView")!;
        var modules = (UserControl)Activator.CreateInstance(type, config, new CheckBox(), new TextBlock())!;
        var width = new Size(320, 500);
        var owner = new Window { Width = 320, Height = 500, FlowDirection = FlowDirection.RightToLeft, Content = modules };
        try
        {
            owner.Show();
            owner.Measure(width);
            owner.Arrange(new Rect(width));
            T Find<T>(string name) where T : Control => modules.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
            void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var status = Find<TextBlock>("modulesCheckpointStatus");
            var restore = Find<Button>("modulesCheckpointRestore");
            var ads = Find<ToggleSwitch>("modulesAdBlock");
            if (restore.IsEnabled || Find<Button>("modulesConnectionReport") is null) throw new Exception("Recovery must be separate from reporting and disabled before preview");

            Click("modulesCheckpointSave");
            Wait(() => status.IsVisible && (status.Text ?? "").Contains("ذخیره شد"));
            var checkpoint = Path.Combine(Utils.StartupPath(), "guiModuleRecovery514", "settings.json");
            var checkpointBytes = File.ReadAllBytes(checkpoint);
            if (File.Exists(Utils.GetConfigPath(Global.ConfigFileName)))
            {
                var app = JsonSerializer.Deserialize<Config>(File.ReadAllText(Utils.GetConfigPath(Global.ConfigFileName)))!;
                if (app.GuiItem.BlockManagedAdvertisingDomains)
                    throw new Exception("Saving a checkpoint must not update app settings.");
            }

            Wait(() => ads.IsEnabled);
            ads.IsChecked = false;
            Wait(() => !config.GuiItem.BlockManagedAdvertisingDomains && ads.IsEnabled);
            var appPath = Utils.GetConfigPath(Global.ConfigFileName);
            var beforeReview = File.ReadAllBytes(appPath);

            config.IndexId = imported;
            Click("modulesCheckpointPreview");
            Wait(() => status.IsVisible && (status.Text ?? "").Contains("سازگار نیستند"));
            if (restore.IsEnabled || !beforeReview.SequenceEqual(File.ReadAllBytes(appPath)))
                throw new Exception("A custom JSON route must not authorize recovery that enables a managed module.");

            config.IndexId = managed;
            Click("modulesCheckpointPreview");
            Wait(() => restore.IsEnabled && (status.Text ?? "").Contains("برای بازیابی تأیید کنید"));
            if (config.GuiItem.BlockManagedAdvertisingDomains || !beforeReview.SequenceEqual(File.ReadAllBytes(appPath)))
                throw new Exception("A recovery preview wrote settings.");

            Click("modulesCheckpointRestore");
            Wait(() => status.IsVisible && (status.Text ?? "").Contains("بازیابی شدند"));
            var restored = JsonSerializer.Deserialize<Config>(File.ReadAllText(appPath))!;
            if (!restored.GuiItem.BlockManagedAdvertisingDomains || !restored.GuiItem.BlockManagedTrackingDomains ||
                restore.IsEnabled || CoreManager.Instance.IsRunning || !checkpointBytes.SequenceEqual(File.ReadAllBytes(checkpoint)))
                throw new Exception("Recovery must restore the reviewed choices, preserve its checkpoint, and never connect.");

            Click("modulesUndo");
            Wait(() => !config.GuiItem.BlockManagedAdvertisingDomains);
            if (!config.GuiItem.BlockManagedTrackingDomains || CoreManager.Instance.IsRunning)
                throw new Exception("Recovery Undo did not preserve unrelated preferences or restarted the core.");
        }
        finally
        {
            ResUI.Culture = oldCulture;
            owner.Close();
        }
        Console.WriteLine("PASS Desktop module checkpoint: private save, imported refusal, nonwriting preview, explicit restore, exact undo and no reconnect.");
    }

    private static string Add(EConfigType type)
    {
        var item = new ProfileItem { IndexId = Guid.NewGuid().ToString("N"), ConfigType = type,
            CoreType = ECoreType.Xray, Address = "checkpoint-fixture.invalid", Port = 443, Remarks = "Module recovery fixture" };
        var insert = SQLiteHelper.Instance.InsertAsync(item);
        Wait(() => insert.IsCompleted);
        if (insert.GetAwaiter().GetResult() != 1) throw new Exception("Could not insert checkpoint fixture");
        return item.IndexId;
    }

    private static void Wait(Func<bool> condition)
    {
        for (var index = 0; index < 280; index++)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Thread.Sleep(20);
        }
        throw new TimeoutException("Desktop module recovery did not reach the expected completed UI state.");
    }
}
