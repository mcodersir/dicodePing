using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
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
        VerifyLiveAppearanceChooser();
        VerifyLiveLocalePreservesSubscriptionDraft();
        VerifyLiveTrayAndEditorTitle();
    }

    private static void VerifyLiveTrayAndEditorTitle()
    {
        var oldDefault = CultureInfo.DefaultThreadCurrentUICulture;
        var oldThread = CultureInfo.CurrentUICulture;
        var oldResource = ResUI.Culture;
        var language = typeof(ThemeSettingViewModel).Assembly.GetType("v2rayN.Desktop.Common.DesktopLiveLanguage")!;
        var apply = language.GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic)!;
        var captions = language.GetMethod("UpdateCaptions", BindingFlags.Static | BindingFlags.NonPublic)!;
        void SetLanguage(string code)
        {
            apply.Invoke(null, new object[] { code });
            Dispatcher.UIThread.RunJobs();
        }

        var icon = TrayIcon.GetIcons(App)!.Single();
        var menu = icon.Menu!;
        var items = menu.Items.OfType<NativeMenuItem>().Where(x => x is not NativeMenuItemSeparator).ToArray();
        if (items.Length != 11)
            throw new Exception("Unexpected tray menu fixture");
        var keys = items.Select(v2rayN.Desktop.Common.TrayCaption.GetKey).ToArray();
        var originalState = items.Select(x => (x.Command, x.IsChecked, x.IsVisible, x.ToggleType)).ToArray();
        var source = new ProfileItem { Remarks = "Original custom outbound", ConfigType = ServiceLib.Enums.EConfigType.Outbound };
        var model = new ServiceLib.ViewModels.AddServer2ViewModel(source);
        var dialog = new AddServer2Window { ViewModel = model };
        try
        {
            SetLanguage("en");
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var draft = dialog.FindControl<TextBox>("txtRemarks")!;
            draft.Text = "Unsaved custom outbound draft";
            var title = dialog.Title;
            var englishHeaders = items.Select(x => x.Header).ToArray();

            SetLanguage("fa");
            if (dialog.Title != ResUI.menuAddCustomOutboundServer || title == dialog.Title
                || !menu.Items.OfType<NativeMenuItem>().Where(x => x is not NativeMenuItemSeparator).SequenceEqual(items)
                || !keys.Zip(items).All(pair => pair.First is not null
                    && ResUI.ResourceManager.GetString(pair.First, ResUI.Culture) == pair.Second.Header)
                || englishHeaders.SequenceEqual(items.Select(x => x.Header)))
                throw new Exception("Actual tray headers or the open custom editor title did not localize");

            SetLanguage("en");
            if (!ReferenceEquals(icon.Menu, menu) || !ReferenceEquals(dialog.ViewModel, model)
                || !dialog.IsVisible || dialog.Title != title || draft.Text != "Unsaved custom outbound draft"
                || !originalState.SequenceEqual(items.Select(x => (x.Command, x.IsChecked, x.IsVisible, x.ToggleType))))
                throw new Exception("Locale change rebuilt the tray/editor or altered its controls/draft");

            Console.WriteLine("PASS 514: actual tray captions and custom-outbound title switch in place without losing the draft");
        }
        finally
        {
            dialog.Close();
            CultureInfo.DefaultThreadCurrentUICulture = oldDefault;
            CultureInfo.CurrentUICulture = oldThread;
            ResUI.Culture = oldResource;
            captions.Invoke(null, new object[] { oldResource ?? oldThread });
        }
    }

    private static void VerifyLiveAppearanceChooser()
    {
        var config = AppManager.Instance.Config.UiItem;
        var oldLanguage = config.CurrentLanguage;
        var oldCulture = ResUI.Culture;
        var oldDefaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
        var oldThreadCulture = CultureInfo.CurrentUICulture;
        config.CurrentLanguage = "en";
        ResUI.Culture = CultureInfo.GetCultureInfo("en");
        var chooser = new ThemeSettingView();
        var host = new Window { Width = 320, Height = 360, Content = chooser };
        try
        {
            host.Show();
            Dispatcher.UIThread.RunJobs();
            var trigger = chooser.FindControl<Button>("chooserButton")!;
            var viewport = chooser.FindControl<ScrollViewer>("chooserViewport")!;
            var languages = chooser.FindControl<ComboBox>("cmbCurrentLanguage")!;
            var flyout = trigger.Flyout!;
            flyout.ShowAt(trigger);
            Dispatcher.UIThread.RunJobs();
            Border Surface() => viewport.GetVisualAncestors().OfType<Border>().First(x => x.Name == "DicodeAppearancePopupSurface");
            var border = Surface();
            var colors = new HashSet<Color>();
            foreach (var scene in new[] { "Desert", "Dusk", "Light", "Dark", "Aquatic" })
            {
                Palette.Invoke(null, new object[] { App, scene, false });
                Dispatcher.UIThread.RunJobs();
                var color = ((ISolidColorBrush)border.Background!).Color;
                if (color != ((ISolidColorBrush)App.Resources["DicodeChooserSurface"]!).Color || Surface() != border)
                    throw new Exception($"Open chooser uses a stale surface for {scene}");
                colors.Add(color);
            }
            languages.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();
            var languagePopup = languages.GetVisualDescendants().OfType<Popup>().Single(x => x.Name == "PART_Popup");
            var menu = languagePopup.Child!.GetSelfAndVisualDescendants().OfType<Border>().Single(x => x.Name == "PopupBorder");
            Color BrushColor(IBrush? brush) => (brush as ISolidColorBrush)?.Color
                ?? throw new Exception("Glass dropdown must use its solid material token");
            Color CheckOpenMenu()
            {
                if (!languages.IsDropDownOpen || !languagePopup.IsOpen || TopLevel.GetTopLevel(menu) is null
                    || !menu.ClipToBounds || menu.CornerRadius != new CornerRadius(14)
                    || menu.Bounds.Width <= 0 || menu.Bounds.Width > 320
                    || BrushColor(menu.BorderBrush) != BrushColor((IBrush)App.Resources["DicodeSurfaceEdge"]!)
                    || BrushColor(menu.Background) != BrushColor((IBrush)App.Resources["DicodeChooserSurface"]!))
                    throw new Exception($"Open language dropdown did not retain the bounded, rounded Glass surface: {menu.Bounds}");
                return BrushColor(menu.Background);
            }
            Palette.Invoke(null, new object[] { App, "Light", false });
            Dispatcher.UIThread.RunJobs();
            var light = CheckOpenMenu();
            Palette.Invoke(null, new object[] { App, "Dark", false });
            Dispatcher.UIThread.RunJobs();
            if (light == CheckOpenMenu()
                || !menu.GetVisualDescendants().OfType<ComboBoxItem>().Any(item =>
                    item.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "en")
                    && item.GetVisualDescendants().OfType<CountryFlagIcon>().Any(icon => icon.SourceText == "GB")))
                throw new Exception("The actual popup did not repaint or render a language row with code and marker");
            languages.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            Dispatcher.UIThread.RunJobs();
            if (languagePopup.IsOpen || languages.IsDropDownOpen || !flyout.IsOpen)
                throw new Exception("Escape must close only the nested dropdown");
            Console.WriteLine("PASS 514: actual nested language dropdown uses live rounded Glass, renders code and flag, and closes with Escape at 320px");
            var before = Avalonia.Automation.AutomationProperties.GetName(languages);
            languages.SelectedValue = "fa";
            Dispatcher.UIThread.RunJobs();
            if (colors.Count != 5 || before == Avalonia.Automation.AutomationProperties.GetName(languages)
                || viewport.FlowDirection != FlowDirection.RightToLeft || ResUI.Culture?.Name != "fa"
                || !languages.GetVisualDescendants().OfType<CountryFlagIcon>().Any(icon => icon.SourceText == "IR")
                || !languages.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "fa"))
                throw new Exception("Open chooser did not update its surface, language labels, flag, code or RTL");
            flyout.Hide();
            Console.WriteLine("PASS 514: open appearance chooser repaints live and switches English/Persian in place");
        }
        finally
        {
            host.Close();
            config.CurrentLanguage = oldLanguage;
            ResUI.Culture = oldCulture;
            CultureInfo.DefaultThreadCurrentUICulture = oldDefaultCulture;
            CultureInfo.CurrentUICulture = oldThreadCulture;
        }
    }

    private static void VerifyLiveLocalePreservesSubscriptionDraft()
    {
        var oldDefaultCulture = CultureInfo.DefaultThreadCurrentUICulture;
        var oldThreadCulture = CultureInfo.CurrentUICulture;
        var oldResourceCulture = ResUI.Culture;
        var language = typeof(ThemeSettingViewModel).Assembly.GetType("v2rayN.Desktop.Common.DesktopLiveLanguage")!;
        var apply = language.GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic)!;
        var captions = language.GetMethod("UpdateCaptions", BindingFlags.Static | BindingFlags.NonPublic)!;
        var original = new SubItem { Id = "locale-draft", Remarks = "Saved subscription", Url = "https://example.invalid/subscription" };
        var model = new ServiceLib.ViewModels.SubEditViewModel(original);
        var dialog = new SubEditWindow { ViewModel = model };
        try
        {
            apply.Invoke(null, ["en"]);
            dialog.Show();
            Dispatcher.UIThread.RunJobs();
            var title = dialog.Title;
            var save = dialog.FindControl<Button>("btnSave")!;
            var oldSave = save.Content;
            var draft = dialog.FindControl<TextBox>("txtRemarks")!;
            draft.Text = "Unsaved live draft";
            Dispatcher.UIThread.RunJobs();
            draft.SelectionStart = 8;
            draft.SelectionEnd = 12;

            apply.Invoke(null, ["fa"]);
            Dispatcher.UIThread.RunJobs();
            if (!dialog.IsVisible || !ReferenceEquals(dialog.ViewModel, model)
                || dialog.Title == title || dialog.Title != ResUI.menuSubSetting
                || Equals(save.Content, oldSave) || !Equals(save.Content, ResUI.TbConfirm)
                || dialog.FlowDirection != FlowDirection.RightToLeft
                || !ReferenceEquals(dialog.FindControl<TextBox>("txtRemarks"), draft)
                || draft.Text != "Unsaved live draft" || model.SelectedSource.Remarks != draft.Text
                || draft.SelectionStart != 8 || draft.SelectionEnd != 12
                || original.Remarks != "Saved subscription")
                throw new Exception("Live locale change didn't update the existing dialog or disturbed its draft");

            apply.Invoke(null, ["en"]);
            Dispatcher.UIThread.RunJobs();
            if (dialog.Title != title || !Equals(save.Content, oldSave)
                || dialog.FlowDirection != FlowDirection.LeftToRight || draft.Text != "Unsaved live draft")
                throw new Exception("Live locale change didn't round-trip the existing dialog");
        }
        finally
        {
            dialog.Close();
            ResUI.Culture = oldResourceCulture;
            CultureInfo.DefaultThreadCurrentUICulture = oldDefaultCulture;
            CultureInfo.CurrentUICulture = oldThreadCulture;
            captions.Invoke(null, [oldResourceCulture ?? oldThreadCulture]);
        }
        Console.WriteLine("PASS 514: existing subscription dialog re-localizes EN/FA without rebuilding or saving its draft");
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
                || toast.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Count(x => x.IsEffectivelyVisible) != 1
                || toast.GetVisualDescendants().OfType<PathIcon>().Any(x => x.IsEffectivelyVisible))
                throw new Exception($"Typed Glass notification failed to render {headline}: cards={string.Join(",", toasts.Select(t => t.NotificationType))}; icons={string.Join(",", toast?.GetVisualDescendants().OfType<Control>().Where(x => x is PathIcon or Avalonia.Controls.Shapes.Path).Select(x => $"{x.GetType().Name}{{{x.Name}}}:{x.IsEffectivelyVisible}") ?? [])}; headlines={string.Join(",", toasts.SelectMany(t => t.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text))}");
        }
        host.Close();
        Console.WriteLine("PASS 514: one visible severity glyph each for localized error, warning and success notices");
    }
}
