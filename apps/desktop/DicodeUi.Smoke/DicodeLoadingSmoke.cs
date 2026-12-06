using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ServiceLib.Enums;
using ServiceLib.Models.Dto;
using ServiceLib.Resx;
using ServiceLib.ViewModels;
using System.Globalization;
using System.Reflection;
using v2rayN.Desktop.Views;

internal static class DicodeLoadingSmoke
{
    internal static void Verify()
    {
        foreach (var rtl in new[] { false, true })
        {
            ResUI.Culture = new CultureInfo(rtl ? "fa-IR" : "en-US");
            var flow = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            var model = new MainWindowViewModel { IsPreparing = false, IsRefreshing = true, RefreshStatus = ResUI.DicodeRefreshRunning };
            var window = new MainWindow { Width = 320, Height = 410, FlowDirection = flow, ViewModel = model };
            // Exercise the real bindings without fetching the startup subscription.
            typeof(MainWindow).GetField("_dicodePingStartupScheduled", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, true);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var cue = window.FindControl<StaticBusyCue>("headerRefreshCue")!;
            var status = ((Grid)cue.Parent!).Children.OfType<TextBlock>().Single();
            var a = cue.TranslatePoint(new Point(), window)!.Value;
            var b = status.TranslatePoint(new Point(), window)!.Value;
            var glyph = (Avalonia.Controls.Shapes.Path)cue.Child!;
            if (!cue.IsEffectivelyVisible || cue.Bounds.Width is <= 0 or > 28
                || Math.Abs(a.Y - b.Y) > 18 || glyph.Fill is not ISolidColorBrush
                || glyph.Transitions is not null || cue.Transitions is not null || cue.IsHitTestVisible
                || AutomationProperties.GetLiveSetting(status) != AutomationLiveSetting.Polite)
                throw new Exception($"Static cue is not positioned in the header status row ({rtl})");
            model.IsRefreshing = false;
            Dispatcher.UIThread.RunJobs();
            if (cue.IsEffectivelyVisible) throw new Exception("Stale header loading cue after refresh");
            var preparation = window.FindControl<StaticBusyCue>("preparationRefreshCue")!;
            model.IsPreparing = model.IsPreparationRefreshing = true;
            model.PreparationStatus = ResUI.DicodeRefreshRunning;
            Dispatcher.UIThread.RunJobs();
            if (!preparation.IsEffectivelyVisible) throw new Exception("Preparation status omitted its static cue");
            model.IsPreparationRefreshing = false;
            Dispatcher.UIThread.RunJobs();
            if (preparation.IsEffectivelyVisible) throw new Exception("Preparation cue survived the refresh stage");
            window.Close();
            VerifyProfileMetric(flow);
            Console.WriteLine($"PASS static inline header and profile metric status at 320px, RTL={rtl}");
        }

        VerifyUpdater();
    }

    private static void VerifyProfileMetric(FlowDirection flow)
    {
        var row = new ProfileItemModel
        {
            RowNumber = 1, Remarks = "Node", Address = "example.invalid", ConfigType = EConfigType.VLESS,
            DelayVal = "42 ms", IsLatencyTesting = true, IsSpeedTesting = true,
            IsLocationTesting = true, IsSecurityTesting = true, IsSanctionsTesting = true,
        };
        var view = new ProfilesView { FlowDirection = flow };
        view.FindControl<Border>("emptyProfiles")!.IsVisible = false;
        view.FindControl<ListBox>("lstProfiles")!.ItemsSource = new[] { row };
        var host = new Window { Width = 320, Height = 600, Content = view };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var dots = view.GetVisualDescendants().OfType<TextBlock>().Where(b => b.Classes.Contains("DicodeBusyMetric")).ToArray();
        if (dots.Length != 5 || dots.Any(dot => !dot.IsEffectivelyVisible || dot.Bounds.Width <= 0
            || dot.Parent is not Grid slot || !slot.ClipToBounds || dot.Bounds.Width > slot.Bounds.Width + 1
            || AutomationProperties.GetName(dot) != ResUI.DicodeProbeRunning))
            throw new Exception("Profile placeholders overflowed or their accessibility text was omitted");
        var oldBounds = dots[0].Parent is Grid grid ? grid.Bounds.Size : default;
        row.IsLatencyTesting = false;
        Dispatcher.UIThread.RunJobs();
        if (dots[0].IsEffectivelyVisible || dots[0].Parent is not Grid after
            || oldBounds != after.Bounds.Size || !after.Children.OfType<TextBlock>().Any(x => x.Text == "42 ms" && x.IsEffectivelyVisible))
            throw new Exception("Metric replacement left a stale cue, hid a result or shifted the row");
        host.Close();
    }

    private static void VerifyUpdater()
    {
        var type = typeof(CheckUpdateView);
        var operation = type.GetField("_optionalCoreDownload", BindingFlags.Static | BindingFlags.NonPublic)!;
        var percentage = type.GetField("_optionalPercent", BindingFlags.Static | BindingFlags.NonPublic)!;
        var render = type.GetMethod("RenderOptionalState", BindingFlags.Instance | BindingFlags.NonPublic)!;
        using var token = new CancellationTokenSource();
        var model = new CheckUpdateViewModel { IsUpdating = true };
        var view = new CheckUpdateView { ViewModel = model };
        var host = new Window { Width = 320, Height = 520, Content = view };
        host.Show();
        try
        {
            var update = view.FindControl<StaticBusyCue>("updateCheckCue")!;
            var download = view.FindControl<StaticBusyCue>("optionalCoreCue")!;
            var bar = view.FindControl<ProgressBar>("optionalCoreProgress")!;
            Dispatcher.UIThread.RunJobs();
            if (!update.IsEffectivelyVisible || download.IsVisible || bar.IsVisible)
                throw new Exception("Idle optional core download or active update check has the wrong cue");
            model.IsUpdating = false;
            operation.SetValue(null, token);
            percentage.SetValue(null, null);
            render.Invoke(view, null);
            Dispatcher.UIThread.RunJobs();
            if (update.IsVisible || !download.IsVisible || bar.IsVisible)
                throw new Exception("Unknown download showed measured progress");
            percentage.SetValue(null, 37d);
            render.Invoke(view, null);
            Dispatcher.UIThread.RunJobs();
            if (download.IsVisible || !bar.IsVisible || bar.Value != 37 || bar.IsIndeterminate)
                throw new Exception("Known download did not show only its actual progress");
            view.FindControl<Button>("optionalCancelButton")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            if (!token.IsCancellationRequested || !download.IsVisible || bar.IsVisible)
                throw new Exception("Canceling retained a misleading download percentage");
            operation.SetValue(null, null);
            percentage.SetValue(null, null);
            render.Invoke(view, null);
            Dispatcher.UIThread.RunJobs();
            if (download.IsVisible || bar.IsVisible) throw new Exception("Download left an idle cue");
            Console.WriteLine("PASS updater static unknown, measured known and idle states without downloading");
        }
        finally
        {
            operation.SetValue(null, null);
            percentage.SetValue(null, null);
            host.Close();
        }
    }
}
