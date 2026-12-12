using v2rayN.Desktop.Common;
using v2rayN.Desktop.Views;

namespace v2rayN.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (!Design.IsDesignMode)
        {
            GlassSelectionAppearance.Register();
            ScrollEdgeFade.Register();
            Control.LoadedEvent.AddClassHandler<Window>((window, _) =>
            {
                WindowChrome.ApplyGlassBackdrop(window);
                if (OperatingSystem.IsWindows())
                    WindowChrome.Attach(window);
                ClampWindowToWorkingArea(window);
            });
            Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
            {
                ClampWindowToWorkingArea(window);
            });
        }

        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += Dispatcher_UnhandledException;
    }

    private static void ClampWindowToWorkingArea(Window window)
    {
        if (window.WindowState != WindowState.Normal)
            return;
        var screen = window.Screens?.ScreenFromWindow(window) ?? window.Screens?.Primary;
        if (screen is null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
            return;

        var scale = screen.Scaling > 0 && double.IsFinite(screen.Scaling) ? screen.Scaling : 1.0;
        var minW = double.IsFinite(window.MinWidth) && window.MinWidth > 0 ? window.MinWidth : 320;
        var minH = double.IsFinite(window.MinHeight) && window.MinHeight > 0 ? window.MinHeight : 320;
        var maxW = Math.Max(minW, Math.Floor(screen.WorkingArea.Width / scale - 24));
        var maxH = Math.Max(minH, Math.Floor(screen.WorkingArea.Height / scale - 24));

        if (double.IsFinite(window.MaxWidth) && window.MaxWidth > maxW)
            window.MaxWidth = maxW;
        if (double.IsFinite(window.MaxHeight) && window.MaxHeight > maxH)
            window.MaxHeight = maxH;

        var effectiveW = double.IsFinite(window.Width) && window.Width > 0
            ? window.Width
            : (double.IsFinite(window.Bounds.Width) && window.Bounds.Width > 0 ? window.Bounds.Width : Math.Min(maxW, Math.Max(minW, 800)));
        var effectiveH = double.IsFinite(window.Height) && window.Height > 0
            ? window.Height
            : (double.IsFinite(window.Bounds.Height) && window.Bounds.Height > 0 ? window.Bounds.Height : Math.Min(maxH, Math.Max(minH, 600)));

        var clampedW = Math.Clamp(effectiveW, minW, maxW);
        var clampedH = Math.Clamp(effectiveH, minH, maxH);

        if (double.IsFinite(window.Width) && window.Width > maxW)
            window.Width = clampedW;
        else if (!double.IsFinite(window.Width) && effectiveW > maxW)
            window.Width = clampedW;

        if (double.IsFinite(window.Height) && window.Height > maxH)
            window.Height = clampedH;
        else if (!double.IsFinite(window.Height) && effectiveH > maxH)
            window.Height = clampedH;

        var pixelW = Math.Clamp((int)Math.Round(clampedW * scale), 1, Math.Max(1, screen.WorkingArea.Width));
        var pixelH = Math.Clamp((int)Math.Round(clampedH * scale), 1, Math.Max(1, screen.WorkingArea.Height));
        var maxX = Math.Max(screen.WorkingArea.X, screen.WorkingArea.Right - pixelW);
        var maxY = Math.Max(screen.WorkingArea.Y, screen.WorkingArea.Bottom - pixelH);
        var x = Math.Clamp(window.Position.X, screen.WorkingArea.X, maxX);
        var y = Math.Clamp(window.Position.Y, screen.WorkingArea.Y, maxY);
        window.Position = new PixelPoint(x, y);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var viewLocator = SimpleViewLocator.Instance;
        DataTemplates.Add(viewLocator);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (!Design.IsDesignMode)
            {
                AppManager.Instance.InitComponents();
                AppManager.Instance.Config.UiItem.AppearanceStyle = "glass";
                ViewModels.ThemeSettingViewModel.RefreshAppearance();
                ActualThemeVariantChanged += (_, _) =>
                {
                    if (ViewModels.ThemeSettingViewModel.ReadScene() == nameof(ETheme.FollowSystem))
                        ViewModels.ThemeSettingViewModel.RefreshAppearance();
                };
                DataContext = StatusBarViewModel.Instance;
            }

            void CreateMainWindow(bool show) {
                var mainWindowViewModel = new MainWindowViewModel();
                var mainWindow = (MainWindow)viewLocator.Build(mainWindowViewModel);
                mainWindow.ViewModel = mainWindowViewModel;
                desktop.MainWindow = mainWindow;
                if (!Design.IsDesignMode)
                {
                    mainWindow.Opened += (_, _) => Dispatcher.UIThread.Post(async () =>
                    {
                        if (!mainWindow.IsVisible)
                            return;
                        await mainWindow.PromptStartupUpdateAsync();
                    });
                }
                if (show) mainWindow.Show();
            }
            if (!Design.IsDesignMode && AppearanceSetupWindow.NeedsSetup(AppearanceSetupWindow.MarkerPath))
                desktop.MainWindow = new AppearanceSetupWindow(() => CreateMainWindow(true));
            else CreateMainWindow(false);

            if (OperatingSystem.IsMacOS())
            {
                Current?.TryGetFeature<IActivatableLifetime>()?.Activated += OnMacOSActivated;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    #region MacOS Activation

    private void OnMacOSActivated(object? sender, ActivatedEventArgs args)
    {
        if (args.Kind != ActivationKind.Reopen)
        {
            return;
        }

        if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is not MainWindow mainWindow)
        {
            return;
        }

        var isMiniaturized = MacAppUtils.IsWindowMiniaturized(mainWindow);

        Dispatcher.UIThread.Post(() =>
        {
            if (isMiniaturized)
            {
                RestoreMacOSAccessoryPolicyAfterMiniaturize(mainWindow);
                mainWindow.ShowHideWindow(true);
                return;
            }

            if (!AppManager.Instance.Config.UiItem.MacOSShowInDock)
            {
                MacAppUtils.SetActivationPolicyAccessory();
            }

            mainWindow.ShowHideWindow(true);
        });
    }

    private static void RestoreMacOSAccessoryPolicyAfterMiniaturize(MainWindow mainWindow)
    {
        if (AppManager.Instance.Config.UiItem.MacOSShowInDock)
        {
            return;
        }

        mainWindow
            .GetObservable(Window.WindowStateProperty)
            .Skip(1)
            .Where(state => state != WindowState.Minimized)
            .Take(1)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => QueueMacOSAccessoryPolicyRestore(mainWindow));
    }

    private static void QueueMacOSAccessoryPolicyRestore(MainWindow mainWindow)
    {
        // AppKit may keep isMiniaturized set until the Dock restore animation finishes.
        DispatcherTimer.RunOnce(() => RestoreMacOSAccessoryPolicy(mainWindow), TimeSpan.FromMilliseconds(300));
    }

    private static void RestoreMacOSAccessoryPolicy(MainWindow mainWindow)
    {
        if (AppManager.Instance.Config.UiItem.MacOSShowInDock || MacAppUtils.IsWindowMiniaturized(mainWindow))
        {
            return;
        }

        MacAppUtils.SetActivationPolicyAccessory();
        mainWindow.Activate();
        mainWindow.Focus();
    }

    #endregion MacOS Activation

    #region App Event

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject != null)
        {
            Logging.SaveLog("CurrentDomain_UnhandledException", (Exception)e.ExceptionObject);
        }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logging.SaveLog("TaskScheduler_UnobservedTaskException", e.Exception);
    }

    private void Dispatcher_UnhandledException(object? sender, Avalonia.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Logging.SaveLog("Dispatcher_UnhandledException", e.Exception);
        }
        catch
        {
        }
        e.Handled = true;
    }

    private async void MenuAddServerViaClipboardClick(object? sender, EventArgs e)
    {
        try
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: not null })
            {
                AppEvents.AddServerViaClipboardRequested.Publish();
                await Task.Delay(1000);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MenuAddServerViaClipboardClick", ex);
        }
    }

    private async void MenuExit_Click(object? sender, EventArgs e)
    {
        await AppManager.Instance.AppExitAsync(false);
        AppManager.Instance.Shutdown(true);
    }

    #endregion App Event
}
