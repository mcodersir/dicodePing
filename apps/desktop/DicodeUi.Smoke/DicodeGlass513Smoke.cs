using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ServiceLib.Manager;
using ServiceLib.Models.Entities;
using ServiceLib.Resx;
using System.Globalization;
using System.Reflection;
using v2rayN.Desktop.ViewModels;
using v2rayN.Desktop.Views;

internal static class DicodeGlass513Smoke
{
    private static Application App => Application.Current!;
    private static readonly MethodInfo Palette = typeof(ThemeSettingViewModel)
        .GetMethod("ApplyDicodePalette", BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static void VerifyScenes()
    {
        ResUI.Culture = new CultureInfo("fa-IR");
        var config = AppManager.Instance.Config.UiItem;
        config.AppearanceStyle = "classic";
        var storedTheme = config.CurrentTheme;
        var storedFont = config.CurrentFontSize;
        var storedLanguage = config.CurrentLanguage;
        var colors = new HashSet<Color>();
        foreach (var scene in new[] { "Dark", "Light", "Aquatic", "Desert", "Dusk", "NightSky" })
        {
            Palette.Invoke(null, new object[] { App, scene, false });
            colors.Add(((ISolidColorBrush)App.Resources["DicodeSurface"]!).Color);
            if (!Equals(App.Resources["DicodeGlassEnabled"], true) || !Equals(App.Resources["DicodeClassicEnabled"], false)
                || ((ISolidColorBrush)App.Resources["DicodeWindowTint"]!).Color.A is 0 or 255)
                throw new Exception($"Scene {scene} did not retain the translucent Glass material");
        }
        Palette.Invoke(null, new object[] { App, "FollowSystem", false });
        if (colors.Count != 6 || config.CurrentTheme != storedTheme || config.CurrentFontSize != storedFont
            || config.CurrentLanguage != storedLanguage)
            throw new Exception("Glass palette choices are not distinct or wrote unrelated preferences");
        var options = new GlassAppearanceOptions { FlowDirection = FlowDirection.RightToLeft };
        var host = new Window { Width = 320, Height = 360, Content = options };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var picker = options.GetVisualDescendants().OfType<ComboBox>().Single();
        var items = picker.Items.Cast<object>().Select(x => x.ToString()).ToArray();
        if (!new[] { "روشن", "آبی دریایی", "کویر", "گرگ‌ومیش", "آسمان شب" }.All(items.Contains)
            || items.Any(x => x?.Contains("کلاسیک", StringComparison.Ordinal) == true))
            throw new Exception("The actual Persian picker exposes missing or removed style names");
        host.Close();
        Console.WriteLine("PASS 513: former Classic uses distinct, translucent Glass scenes with Persian names");
    }

    internal static void VerifySubscriptions()
    {
        ResUI.Culture = new CultureInfo("fa-IR");
        var host = new Window { Width = 320, Height = 360, FlowDirection = FlowDirection.RightToLeft };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var entries = Enumerable.Range(1, 21).Select(i => new SubItem
        {
            Id = i.ToString(CultureInfo.InvariantCulture), Remarks = $"Subscription {i} · long-test-label-{i:D2}",
        }).Append(new SubItem { Id = "123", Remarks = "کیوان" }).ToArray();
        var dialog = new SubscriptionPickerWindow(host, entries, entries[5]);
        var result = dialog.ShowDialog<SubItem?>(host);
        Dispatcher.UIThread.RunJobs();
        T Control<T>(string name) where T : Control => dialog.GetVisualDescendants().OfType<T>().Single(x => x.Name == name);
        var search = Control<TextBox>("DicodeSubscriptionSearch");
        var choices = Control<ListBox>("DicodeSubscriptionChoices");
        var button = Control<Button>("DicodeSubscriptionConfirm");
        var scroll = choices.GetVisualDescendants().OfType<ScrollViewer>().Single();
        if (dialog.Bounds.Width > host.Bounds.Width || dialog.Bounds.Height > host.Bounds.Height
            || scroll.Extent.Height <= scroll.Viewport.Height || !ReferenceEquals(choices.SelectedItem, entries[5]))
            throw new Exception($"Subscription modal is clipped, lacks scrolling or lost the active choice; {dialog.Bounds} / {host.Bounds}");
        search.Text = "not-a-subscription";
        Dispatcher.UIThread.RunJobs();
        if (choices.ItemCount != 0 || !Control<TextBlock>("DicodeSubscriptionNoMatches").IsVisible || button.IsEnabled)
            throw new Exception("Search didn't show the disabled empty state");
        search.Text = "كيوان";
        Dispatcher.UIThread.RunJobs();
        if (choices.ItemCount != 1 || !button.IsEnabled) throw new Exception("Persian/Arabic search did not normalize keys");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        if (!result.IsCompletedSuccessfully || result.Result?.Id != "123") throw new Exception("Confirm did not return selected subscription");
        dialog = new SubscriptionPickerWindow(host, entries, entries[5]);
        var cancelled = dialog.ShowDialog<SubItem?>(host);
        Dispatcher.UIThread.RunJobs();
        Control<Button>("DicodeSubscriptionCancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        if (!cancelled.IsCompletedSuccessfully || cancelled.Result is not null) throw new Exception("Cancel changed the current subscription");
        host.Close();
        Console.WriteLine("PASS 513: 320px RTL modal scroll, filter, empty state, select and cancel");
    }

    internal static void VerifyScrollFade()
    {
        var viewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Border { Width = 900, Height = 820, Background = Brushes.Blue },
        };
        var host = new Window { Width = 320, Height = 360, Content = viewer };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        var presenter = viewer.GetVisualDescendants().OfType<ScrollContentPresenter>().Single();
        DrawingBrush Mask() => (presenter.OpacityMask as DrawingBrush) ?? throw new Exception("Scrollable content has no edge mask");
        var start = Mask();
        var startCells = ((DrawingGroup)start.Drawing!).Children.Count;
        viewer.Offset = new Vector(50, 80);
        Dispatcher.UIThread.RunJobs();
        var middleCells = ((DrawingGroup)Mask().Drawing!).Children.Count;
        if (startCells != 4 || middleCells != 9 || viewer.GetVisualDescendants().OfType<ScrollBar>().Count() < 2)
            throw new Exception($"Viewport masks don't respect all clipping sides ({startCells}, {middleCells})");
        viewer.Content = new Border { Width = 30, Height = 30, Background = Brushes.Blue };
        Dispatcher.UIThread.RunJobs();
        if (presenter.OpacityMask is not null) throw new Exception("Non-scrollable content was faded");
        host.Close();
        Console.WriteLine("PASS 513: two-axis scroll fades only the clipped sides, leaving scrollbars available");
    }

    internal static void VerifyNotices()
    {
        ResUI.Culture = new CultureInfo("fa-IR");
        var host = new MainWindow { ViewModel = new ServiceLib.ViewModels.MainWindowViewModel(), Width = 320, Height = 380, FlowDirection = FlowDirection.RightToLeft };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        NoticeManager.Instance.Enqueue("آزمایش خطا: لطفاً دوباره تلاش کنید.", NoticeSeverity.Error);
        NoticeManager.Instance.Enqueue("آزمایش هشدار: اشتراک را بررسی کنید.", NoticeSeverity.Warning);
        NoticeManager.Instance.Enqueue("آزمایش موفقیت: ذخیره شد.", NoticeSeverity.Success);
        Dispatcher.UIThread.RunJobs();
        var toasts = host.GetVisualDescendants().OfType<NotificationCard>().ToArray();
        foreach (var (type, headline) in new[] { (NotificationType.Error, "کار انجام نشد"),
            (NotificationType.Warning, "نیاز به توجه"), (NotificationType.Success, "انجام شد") })
        {
            var toast = toasts.SingleOrDefault(x => x.NotificationType == type);
            if (toast is null || !toast.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == headline)
                || !toast.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any())
                throw new Exception($"Typed Glass notification failed to render {headline}: cards={string.Join(",", toasts.Select(t => t.NotificationType))}; headlines={string.Join(",", toasts.SelectMany(t => t.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text))}");
        }
        host.Close();
        Console.WriteLine("PASS 513: app's notification manager renders distinct localized error, warning and success icons");
    }
}
