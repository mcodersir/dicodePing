using Avalonia.Layout;
using NativeWebView.Core;
using ServiceLib.Common;
using ServiceLib.Services;
using System.Text.Json;

namespace v2rayN.Desktop.Views;

/// <summary>An offline test page. This is intentionally not an OS location provider.</summary>
public sealed class LocationSimulationWindow : Window
{
    private readonly CancellationTokenSource _closing = new();
    private NativeWebView.Controls.NativeWebView? _web;
    private bool _closed;
    private string? _allowedPage;

    internal LocationSimulationWindow(DesktopModuleManager.LocalLabSubmit submit, bool autoPreviewActive = false)
    {
        Name = "localLocationLabWindow";
        Title = FoxUi.T("آزمایش و انتخاب موقعیت GPS", "GPS location picker & verifier");
        var persian = FoxUi.T("fa", "en") == "fa";
        FoxUi.BindFlowDirection(this);
        Width = 620;
        Height = 640;
        MinWidth = 315;
        MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var config = AppManager.Instance.Config;
        var effective = config is not null ? DesktopGpsSpoofingService.GetEffectiveCoordinates(config) : null;
        var initialLat = effective is not null ? effective.Latitude.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : "35.6892";
        var initialLon = effective is not null ? effective.Longitude.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) : "51.3890";
        var initialAcc = effective is not null ? effective.AccuracyMeters.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "20";
        var selectedLabel = effective?.Label ?? "";

        var latitude = Input("عرض جغرافیایی", "Latitude", initialLat);
        var longitude = Input("طول جغرافیایی", "Longitude", initialLon);
        var accuracy = Input("دقت (متر)", "Accuracy (metres)", initialAcc);
        var presetToggle = new Button { Content = FoxUi.T("انتخاب شهر آماده", "Choose a preset city") };
        var presetSearchLabel = FoxUi.T("جست‌وجوی شهر یا کشور", "Search cities or countries");
        var presetSearch = new TextBox
        {
            Name = "locationPresetSearch", PlaceholderText = presetSearchLabel, MaxLength = 64,
        };
        Avalonia.Automation.AutomationProperties.SetName(presetSearch, presetSearchLabel);
        var presetList = new ListBox { Name = "locationPresetResults", MaxHeight = 145 };
        Avalonia.Automation.AutomationProperties.SetName(presetList, FoxUi.T("شهرهای آماده", "Preset cities"));
        var presetEmpty = new TextBlock
        {
            Text = FoxUi.T("شهری با این نام پیدا نشد.", "No matching city."),
            TextWrapping = TextWrapping.Wrap, IsVisible = false,
        };
        var presetApply = new Button
        {
            Content = FoxUi.T("استفاده از مختصات شهر", "Use city coordinates"), IsEnabled = false,
        };
        var presetPicker = new StackPanel
        {
            IsVisible = false, Spacing = 6, Children = { presetSearch, presetList, presetEmpty, presetApply },
        };
        IReadOnlyList<GpsLocationPresets.Preset> matches = [];
        presetSearch.TextChanged += (_, _) => UpdatePresets();
        presetList.SelectionChanged += (_, _) => presetApply.IsEnabled = presetList.SelectedIndex >= 0;
        presetToggle.Click += (_, _) =>
        {
            presetPicker.IsVisible = !presetPicker.IsVisible;
            if (!presetPicker.IsVisible) return;
            UpdatePresets();
            presetSearch.Focus();
        };

        void UpdatePresets()
        {
            matches = GpsLocationPresets.Search(presetSearch.Text);
            presetList.ItemsSource = matches.Select(preset => preset.Label(persian)).ToArray();
            presetList.SelectedIndex = -1;
            presetList.IsVisible = matches.Count > 0;
            presetEmpty.IsVisible = matches.Count == 0;
        }

        GpsLabPoints? savedPoints = null;
        var pendingHistory = new GpsLabPoints();
        var persistence = GpsLabPersistence.Shared;
        var lifetime = _closing.Token;
        long saveRevision = 0;
        var mapHint = FoxUi.T("نقشهٔ شماتیک آفلاین: برای پر کردن مختصات آزمایشی روی نقشه بزنید؛ برای دقت بیشتر، از کادرهای مختصات استفاده کنید.",
            "Offline schematic map: click to fill the test coordinates; use the fields for a precise point.");
        var map = new GpsLabMap(mapHint);
        var mapToggle = new Button { Content = FoxUi.T("انتخاب روی نقشهٔ آفلاین", "Pick on the offline map") };
        var mapHolder = new StackPanel
        {
            IsVisible = false, Spacing = 6,
            Children =
            {
                new TextBlock { Text = mapHint, TextWrapping = TextWrapping.Wrap },
                new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = map },
            },
        };
        var favorite = new Button();
        var savedToggle = new Button
        {
            Content = FoxUi.T("علاقه‌مندی‌ها و آزمایش‌های اخیر", "Favorites and recent tests"),
            IsEnabled = false,
        };
        var favorites = new StackPanel { Spacing = 4 };
        var recents = new StackPanel { Spacing = 4 };
        var clearHistory = new Button { Content = FoxUi.T("پاک کردن آزمایش‌های اخیر", "Clear recent tests") };
        var savedPanel = new StackPanel
        {
            IsVisible = false, Spacing = 6,
            Children =
            {
                new TextBlock { Text = FoxUi.T("نقاط آزمایشی موردعلاقه", "Favorite test points") },
                favorites,
                new TextBlock { Text = FoxUi.T("نقاط آزمایشی اخیر", "Recent test points") },
                recents, clearHistory,
            },
        };
        var storeStatus = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = FoxUi.T("در حال خواندن نقاط آزمایشی ذخیره‌شده…", "Loading saved test points…"),
        };
        void SelectPoint(GpsLabPoint point)
        {
            latitude.Text = GpsLabPoint.Input(point.Latitude);
            longitude.Text = GpsLabPoint.Input(point.Longitude);
            RefreshSelection();
        }
        void RefreshSelection()
        {
            var valid = GpsLabPoint.TryParse(latitude.Text, longitude.Text, out var point);
            map.Select(valid ? point : null);
            favorite.IsEnabled = valid && savedPoints is not null;
            favorite.Content = valid && savedPoints?.IsFavorite(point) == true
                ? FoxUi.T("حذف از علاقه‌مندی‌ها", "Remove from favorites")
                : FoxUi.T("افزودن به علاقه‌مندی‌ها", "Save as favorite");
        }
        void FillPoints(StackPanel panel, IReadOnlyList<GpsLabPoint> selections)
        {
            panel.Children.Clear();
            if (selections.Count == 0)
                panel.Children.Add(new TextBlock { Text = FoxUi.T("هنوز نقطهٔ آزمایشی ندارید.", "No test points yet.") });
            foreach (var point in selections)
            {
                var item = new Button
                {
                    Content = $"{GpsLabPoint.Input(point.Latitude)}, {GpsLabPoint.Input(point.Longitude)}",
                    FlowDirection = FlowDirection.LeftToRight,
                };
                item.Click += (_, _) => SelectPoint(point);
                panel.Children.Add(item);
            }
        }
        void RefreshSaved()
        {
            if (savedPoints is not { } points) return;
            FillPoints(favorites, points.Favorites);
            FillPoints(recents, points.Recent);
            clearHistory.IsVisible = points.Recent.Count > 0;
            RefreshSelection();
        }
        async Task ObserveSaveAsync(Task<GpsLabPersistence.SaveResult> pending, long revision)
        {
            try
            {
                var result = await pending.WaitAsync(lifetime).ConfigureAwait(false);
                if (result == GpsLabPersistence.SaveResult.Superseded || lifetime.IsCancellationRequested) return;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_closed || revision != saveRevision) return;
                    storeStatus.IsVisible = result == GpsLabPersistence.SaveResult.Failed;
                    storeStatus.Text = FoxUi.T("نقاط آزمایشی روی این دستگاه ذخیره نشدند.",
                        "Could not save your test points on this device.");
                });
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        void Persist()
        {
            if (savedPoints is not { } points) return;
            RefreshSaved();
            storeStatus.IsVisible = false;
            var revision = ++saveRevision;
            _ = ObserveSaveAsync(persistence.QueueSave(points), revision);
        }
        async Task HydrateAsync()
        {
            try
            {
                var stored = await persistence.LoadAsync(lifetime).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_closed || savedPoints is not null) return;
                    // No favorite/history edits are allowed before hydration, but a test may
                    // already have been submitted. Fold only those bounded recent actions in.
                    var early = pendingHistory.Recent;
                    foreach (var point in early.Reverse()) stored.RecordSuccessfulTest(point);
                    savedPoints = stored;
                    savedToggle.IsEnabled = true;
                    storeStatus.IsVisible = false;
                    RefreshSaved();
                    if (early.Count > 0) Persist();
                });
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        presetApply.Click += (_, _) =>
        {
            var index = presetList.SelectedIndex;
            if (index < 0 || index >= matches.Count) return;
            var preset = matches[index];
            selectedLabel = preset.Label(persian);
            if (GpsLabPoint.TryParse(preset.Latitude, preset.Longitude, out var point)) SelectPoint(point);
            presetPicker.IsVisible = false;
            presetToggle.Focus();
        };
        map.Picked += SelectPoint;
        mapToggle.Click += (_, _) => mapHolder.IsVisible = !mapHolder.IsVisible;
        latitude.TextChanged += (_, _) => RefreshSelection();
        longitude.TextChanged += (_, _) => RefreshSelection();
        favorite.Click += (_, _) =>
        {
            if (savedPoints is not { } points || !GpsLabPoint.TryParse(latitude.Text, longitude.Text, out var point)) return;
            points.ToggleFavorite(point);
            Persist();
        };
        savedToggle.Click += (_, _) => savedPanel.IsVisible = !savedPanel.IsVisible;
        clearHistory.Click += (_, _) =>
        {
            if (savedPoints is not { } points) return;
            points.ClearHistory();
            Persist();
        };
        RefreshSelection();

        var applySpoof = new Button { Name = "applyGpsSpoofingButton", Content = FoxUi.T("اعمال به ماژول جعل GPS", "Apply to GPS spoofing") };
        var launchMaps = new Button { Name = "launchSpoofedMapsButton", Content = FoxUi.T("باز کردن Google Maps با GPS جعلی", "Launch Browser with Spoofed GPS") };
        var place = new Button { IsEnabled = false, Content = FoxUi.T("آزمایش موقعیت", "Test location") };
        var clear = new Button { IsEnabled = false, Content = FoxUi.T("پاک‌کردن", "Clear") };
        var close = new Button { Name = "closeLocalLocationLab", Content = FoxUi.T("بستن", "Close") };
        var installDeps = new Button { Name = "installEmbeddedBrowserDepsButton", Content = FoxUi.T("نصب خودکار پیش‌نیازها", "Auto-Install Packages"), IsVisible = false };
        var manualInstall = new Button { Name = "manualEmbeddedBrowserInstallButton", Content = FoxUi.T("نصب با پنجرهٔ ویندوز", "Windows Wizard Install"), IsVisible = false };
        var retryBrowser = new Button { Name = "retryEmbeddedBrowserButton", Content = FoxUi.T("تلاش دوباره", "Retry"), IsVisible = false };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = FoxUi.T("در حال آماده‌سازی مرورگر آزمایش…", "Preparing the test browser…") };
        var bootstrapProgress = new ProgressBar
        {
            Name = "locationBootstrapProgressBar",
            Minimum = 0,
            Maximum = 100,
            Height = 8,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsVisible = false,
        };
        var host = new Border { MinHeight = 210, CornerRadius = new CornerRadius(14), ClipToBounds = true };
        var controls = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = FoxUi.T("از نقشهٔ آفلاین یا شهرهای آماده برای انتخاب مختصات سفارشی و بررسی در مرورگر داخلی استفاده کنید.",
                        "Use the offline map or preset cities to choose custom coordinates and verify them in the embedded browser."),
                    TextWrapping = TextWrapping.Wrap,
                },
                new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { mapToggle, presetToggle, savedToggle } },
                mapHolder, presetPicker, savedPanel, latitude, longitude, accuracy, favorite, storeStatus,
                new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { applySpoof, launchMaps, place, clear, close } },
                state,
                bootstrapProgress,
                new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { installDeps, manualInstall, retryBrowser } },
                host,
            },
        };
        Content = new ScrollViewer { Content = controls, Padding = new Thickness(18) };
        close.Click += (_, _) => Close();
        applySpoof.Click += async (_, _) =>
        {
            if (!LocationSimulationPage.TryPoint(latitude.Text, longitude.Text, accuracy.Text, out var point) || point is null)
            {
                state.Text = FoxUi.T("عرض: ۹۰- تا ۹۰، طول: ۱۸۰- تا ۱۸۰، دقت: ۰ تا ۱۰۰٬۰۰۰ متر.",
                    "Enter latitude −90 to 90, longitude −180 to 180 and accuracy 0 to 100,000 metres.");
                return;
            }
            if (AppManager.Instance.Config is { } cfg)
            {
                cfg.GuiItem.GpsSpoofingEnabled = true;
                cfg.GuiItem.GpsSpoofingMode = "custom";
                cfg.GuiItem.GpsLatitude = point.Latitude;
                cfg.GuiItem.GpsLongitude = point.Longitude;
                cfg.GuiItem.GpsAccuracyMeters = point.Accuracy;
                cfg.GuiItem.GpsLocationLabel = string.IsNullOrWhiteSpace(selectedLabel)
                    ? $"{point.Latitude:0.####}, {point.Longitude:0.####}"
                    : selectedLabel;
                await ConfigHandler.SaveConfig(cfg);
                await DesktopGpsSpoofingService.TryApplyCdpGeolocationOverrideAsync(cfg, _closing.Token);
                DesktopGpsSpoofingService.NotifyUpdated();
            }
            if (_web is not null)
                ShowPoint(point);
            state.Text = FoxUi.T(
                $"مختصات سفارشی ذخیره و فعال شد: \u2066{point.Latitude:0.####}, {point.Longitude:0.####}\u2069",
                $"Custom coordinates saved & active: {point.Latitude:0.####}, {point.Longitude:0.####}");
        };
        launchMaps.Click += async (_, _) =>
        {
            if (AppManager.Instance.Config is not { } cfg) return;
            launchMaps.IsEnabled = false;
            try
            {
                if (LocationSimulationPage.TryPoint(latitude.Text, longitude.Text, accuracy.Text, out var point) && point is not null)
                {
                    cfg.GuiItem.GpsSpoofingEnabled = true;
                    cfg.GuiItem.GpsSpoofingMode = "custom";
                    cfg.GuiItem.GpsLatitude = point.Latitude;
                    cfg.GuiItem.GpsLongitude = point.Longitude;
                    cfg.GuiItem.GpsAccuracyMeters = point.Accuracy;
                    cfg.GuiItem.GpsLocationLabel = string.IsNullOrWhiteSpace(selectedLabel)
                        ? $"{point.Latitude:0.####}, {point.Longitude:0.####}"
                        : selectedLabel;
                    await ConfigHandler.SaveConfig(cfg);
                    DesktopGpsSpoofingService.NotifyUpdated();
                }
                var result = await DesktopGpsSpoofingService.LaunchSpoofedMapsBrowserAsync(cfg, "https://www.google.com/maps", _closing.Token);
                state.Text = result.Success
                    ? FoxUi.T("Google Maps در مرورگر با GPS جعلی باز شد.", "Launched Google Maps in Chromium with spoofed GPS.")
                    : (result.ErrorCode == "browser_not_found"
                        ? FoxUi.T("مرورگر Chrome / Edge / Brave پیدا نشد.", "Chrome, Edge, or Brave browser was not found.")
                        : FoxUi.T("اجرای مرورگر با خطا روبرو شد.", "Failed to launch browser."));
            }
            finally { launchMaps.IsEnabled = true; }
        };
        place.Click += (_, _) =>
        {
            if (_web is null || _closed) return;
            if (!LocationSimulationPage.TryPoint(latitude.Text, longitude.Text, accuracy.Text, out var point))
            {
                state.Text = FoxUi.T("عرض: ۹۰- تا ۹۰، طول: ۱۸۰- تا ۱۸۰، دقت: ۰ تا ۱۰۰٬۰۰۰ متر.",
                    "Enter latitude −90 to 90, longitude −180 to 180 and accuracy 0 to 100,000 metres.");
                return;
            }
            if (submit(() => ShowPoint(point)) && GpsLabPoint.TryParse(latitude.Text, longitude.Text, out var selected))
            {
                // A valid request was accepted by the contained WebView; no real GPS read is made.
                if (savedPoints is { } points)
                {
                    points.RecordSuccessfulTest(selected);
                    Persist();
                }
                else pendingHistory.RecordSuccessfulTest(selected);
            }
        };
        clear.Click += (_, _) => ShowPoint(null);
        Closed += (_, _) =>
        {
            _closed = true;
            _closing.Cancel();
            _web?.Dispose();
            _web = null;
            _allowedPage = null;
            _closing.Dispose();
        };
        var attemptedWindowsBootstrap = false;
        var initializingBrowser = false;

        async Task InitializeEmbeddedBrowserAsync()
        {
            if (initializingBrowser || _closed) return;
            initializingBrowser = true;
            installDeps.IsVisible = false;
            retryBrowser.IsVisible = false;
            try
            {
                if (OperatingSystem.IsWindows() && !EmbeddedBrowserBootstrapper.IsWindowsWebView2Installed() && !attemptedWindowsBootstrap)
                {
                    attemptedWindowsBootstrap = true;
                    await EmbeddedBrowserBootstrapper.EnsureWindowsWebView2Async(
                        msg => Dispatcher.UIThread.Post(() => { if (!_closed) state.Text = msg; }),
                        _closing.Token);
                }

                if (_closed) return;
                state.Text = FoxUi.T("در حال آماده‌سازی مرورگر آزمایش…", "Preparing the test browser…");
                host.Child = null;
                _web?.Dispose();
                _web = null;

                if (OperatingSystem.IsWindows()) NativeWebView.Platform.Windows.NativeWebViewPlatformWindowsModule.RegisterDefault();
                else if (OperatingSystem.IsMacOS()) NativeWebView.Platform.macOS.NativeWebViewPlatformMacOSModule.RegisterDefault();
                else if (OperatingSystem.IsLinux()) NativeWebView.Platform.Linux.NativeWebViewPlatformLinuxModule.RegisterDefault();
                else throw new PlatformNotSupportedException();

                var web = new NativeWebView.Controls.NativeWebView { IsDevToolsEnabled = false, IsContextMenuEnabled = false };
                _web = web;
                var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                var userDataFolder = !string.IsNullOrWhiteSpace(localAppData)
                    ? Path.Combine(localAppData, "DicodePing", "WebView2", "LocationLab")
                    : Path.Combine(Path.GetTempPath(), "DicodePing", "WebView2", "LocationLab");
                Directory.CreateDirectory(userDataFolder);
                if (OperatingSystem.IsWindows())
                    Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", userDataFolder);
                web.InstanceConfiguration.EnvironmentOptions.UserDataFolder = userDataFolder;
                web.InstanceConfiguration.ControllerOptions.IsInPrivateModeEnabled = true;
                web.InstanceConfiguration.ControllerOptions.IsPasswordAutosaveEnabled = false;
                web.InstanceConfiguration.ControllerOptions.IsGeneralAutofillEnabled = false;
                web.InstanceConfiguration.ControllerOptions.RedactNavigationDetails = true;
                web.NavigationStarted += (_, e) =>
                    e.Cancel = !string.Equals(e.Uri?.OriginalString, _allowedPage, StringComparison.Ordinal);
                web.NewWindowRequested += (_, e) => e.Handled = true;
                web.NavigationCompleted += (_, e) => Dispatcher.UIThread.Post(() =>
                {
                    if (_closed) return;
                    state.Text = e.IsSuccess
                        ? FoxUi.T("صفحهٔ آزمایش آماده است.", "Test page ready.")
                        : FoxUi.T("صفحهٔ آزمایش باز نشد. دوباره تلاش کنید.", "The test page did not load. Try again.");
                });
                host.Child = web;
                await web.InitializeAsync(_closing.Token);
                if (_closed) return;
                place.IsEnabled = clear.IsEnabled = true;
                if (autoPreviewActive && LocationSimulationPage.TryPoint(latitude.Text, longitude.Text, accuracy.Text, out var initialPoint))
                    ShowPoint(initialPoint);
                else
                    ShowPoint(null);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (_closed) return;
                Logging.SaveLog("Location lab browser initialization", ex);
                host.Child = null;
                _web?.Dispose();
                _web = null;
                if (OperatingSystem.IsWindows() && !attemptedWindowsBootstrap)
                {
                    attemptedWindowsBootstrap = true;
                    initializingBrowser = false;
                    var installed = await EmbeddedBrowserBootstrapper.EnsureWindowsWebView2Async(
                        progress => Dispatcher.UIThread.Post(() =>
                        {
                            if (_closed) return;
                            state.Text = progress.Message;
                            var active = progress.Stage is "downloading" or "installing" or "verifying";
                            bootstrapProgress.IsVisible = active;
                            bootstrapProgress.IsIndeterminate = progress.IsIndeterminate;
                            if (progress.Percent is double pct) bootstrapProgress.Value = pct;
                        }),
                        _closing.Token);
                    if (_closed) return;
                    bootstrapProgress.IsVisible = false;
                    if (installed)
                    {
                        await InitializeEmbeddedBrowserAsync();
                        return;
                    }
                    manualInstall.IsVisible = true;
                }
                bootstrapProgress.IsVisible = false;
                if (OperatingSystem.IsLinux()) installDeps.IsVisible = true;
                if (OperatingSystem.IsWindows()) manualInstall.IsVisible = true;
                retryBrowser.IsVisible = true;
                if (string.IsNullOrWhiteSpace(state.Text))
                    state.Text = EmbeddedBrowserBootstrapper.GetFailureHint();
            }
            finally
            {
                initializingBrowser = false;
            }
        }

        manualInstall.Click += (_, _) =>
        {
            if (EmbeddedBrowserBootstrapper.TryLaunchInteractiveWindowsInstaller(out _))
            {
                state.Text = FoxUi.T(
                    "نصب‌کنندهٔ ویندوز باز شد. پس از پایان نصب، «تلاش دوباره» را بزنید.",
                    "Windows installer launched. Click Retry once installation finishes.");
                retryBrowser.IsVisible = true;
            }
        };
        installDeps.Click += async (_, _) =>
        {
            if (initializingBrowser || _closed) return;
            installDeps.IsEnabled = false;
            retryBrowser.IsEnabled = false;
            try
            {
                var ok = await EmbeddedBrowserBootstrapper.InstallLinuxDependenciesAsync(
                    progress => Dispatcher.UIThread.Post(() =>
                    {
                        if (_closed) return;
                        state.Text = progress.Message;
                        var active = progress.Stage is "downloading" or "installing" or "verifying";
                        bootstrapProgress.IsVisible = active;
                        bootstrapProgress.IsIndeterminate = progress.IsIndeterminate;
                        if (progress.Percent is double pct) bootstrapProgress.Value = pct;
                    }),
                    _closing.Token);
                if (_closed) return;
                bootstrapProgress.IsVisible = false;
                if (ok)
                {
                    installDeps.IsVisible = false;
                    await InitializeEmbeddedBrowserAsync();
                }
                else
                {
                    state.Text = EmbeddedBrowserBootstrapper.GetFailureHint();
                    retryBrowser.IsVisible = true;
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (!_closed)
                {
                    bootstrapProgress.IsVisible = false;
                    installDeps.IsEnabled = true;
                    retryBrowser.IsEnabled = true;
                }
            }
        };
        retryBrowser.Click += async (_, _) => await InitializeEmbeddedBrowserAsync();

        Opened += (_, _) => _ = HydrateAsync();
        Opened += async (_, _) => await InitializeEmbeddedBrowserAsync();

        TextBox Input(string fa, string en, string value)
        {
            var label = FoxUi.T(fa, en);
            var box = new TextBox { Text = value, PlaceholderText = label, FlowDirection = FlowDirection.LeftToRight };
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            return box;
        }

        bool ShowPoint(LocationSimulationPage.Point? point)
        {
            if (_closed || _web is null) return false;
            try
            {
                _allowedPage = LocationSimulationPage.UriFor(point, persian);
                _web.Navigate(_allowedPage);
                return true;
            }
            catch (Exception)
            {
                state.Text = FoxUi.T("صفحهٔ آزمایش باز نشد. دوباره تلاش کنید.", "The test page did not load. Try again.");
                return false;
            }
        }
    }
}

internal static class LocationSimulationPage
{
    internal sealed record Point(double Latitude, double Longitude, double Accuracy);

    internal static bool TryPoint(string? lat, string? lon, string? accuracy, out Point? point)
    {
        point = null;
        if (!GpsLabPoint.TryParse(lat, lon, out var coordinate)
            || !GpsLabPoint.TryAccuracy(accuracy, out var a))
            return false;
        point = new Point(coordinate.Latitude, coordinate.Longitude, a);
        return true;
    }

    internal static string UriFor(Point? point, bool persian) =>
        "data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(HtmlFor(point, persian)));

    internal static string HtmlFor(Point? point, bool persian) => Page
        .Replace("__POINT__", JsonSerializer.Serialize(point), StringComparison.Ordinal)
        .Replace("__LANG__", persian ? "fa" : "en", StringComparison.Ordinal);

    // Offline fixture with a test double for the browser API, not a script injected into another site.
    private const string Page = """
        <!doctype html>
        <html lang="__LANG__">
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
        <style>
        :root { color-scheme: light dark; }
        body { font: 1rem system-ui; margin: 0; padding: 1rem; }
        h1 { font-size: 1rem; margin: 0 0 .65rem; }
        output { display:block; white-space: pre-wrap; overflow-wrap: anywhere; }
        </style>
        <h1 id="heading"></h1>
        <output id="result" aria-live="polite"></output>
        <script>
        "use strict";
        const point = __POINT__;
        const fa = document.documentElement.lang === "fa";
        document.documentElement.dir = fa ? "rtl" : "ltr";
        const output = document.getElementById("result");
        document.getElementById("heading").textContent = fa ? "خروجی API موقعیت در مرورگر آزمایش" : "Test browser Geolocation API output";
        let lastId = 0;
        const scheduled = new Map();
        const sample = () => Object.freeze({
            coords: Object.freeze({latitude: point.Latitude, longitude: point.Longitude,
                accuracy: point.Accuracy, altitude: null, altitudeAccuracy: null, heading: null, speed: null}),
            timestamp: Date.now()
        });
        const deliver = (success, failure) => {
            if (point) success(sample());
            else if (failure) failure(Object.freeze({code: 2, message: "No simulated position is set"}));
        };
        const testGeolocation = Object.freeze({
            getCurrentPosition(success, failure) { setTimeout(() => deliver(success, failure), 0); },
            watchPosition(success, failure) {
                const id = ++lastId;
                const timer = setTimeout(() => { scheduled.delete(id); deliver(success, failure); }, 0);
                scheduled.set(id, timer);
                return id;
            },
            clearWatch(id) {
                clearTimeout(scheduled.get(id));
                scheduled.delete(id);
            }
        });
        try {
            Object.defineProperty(navigator, "geolocation", { value: testGeolocation, configurable: false });
            navigator.geolocation.getCurrentPosition(({coords}) => {
                output.dataset.latitude = coords.latitude;
                output.dataset.longitude = coords.longitude;
                output.dataset.accuracy = coords.accuracy;
                output.textContent = fa
                    ? `عرض: ${coords.latitude}\nطول: ${coords.longitude}\nدقت: ${coords.accuracy} متر`
                    : `Latitude: ${coords.latitude}\nLongitude: ${coords.longitude}\nAccuracy: ${coords.accuracy} m`;
            }, ({code}) => {
                output.dataset.error = code;
                output.textContent = fa ? "موقعیت آزمایشی تنظیم نشده است." : "No simulated position is set.";
            });
        } catch {
            output.dataset.error = "fixture";
            output.textContent = fa ? "آماده‌سازی API آزمایش انجام نشد." : "The test API could not be initialized.";
        }
        </script>
        </html>
        """;
}
