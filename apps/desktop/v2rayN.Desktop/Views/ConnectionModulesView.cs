using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView : UserControl
{
    private readonly Config _config;
    private readonly DesktopModuleManager _modules = DesktopModuleManager.Instance;
    private readonly CheckBox _basicCheck;
    private readonly TextBlock _basicCheckDetails;
    private readonly TextBlock _basicCheckCaption = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Func<Task> _refreshCapabilityUi;
    private readonly ToggleSwitch _adBlock = new() { Name = "modulesAdBlock" };
    private readonly ToggleSwitch _routeCheck = new() { Name = "modulesRouteCheck" };
    private readonly ToggleSwitch _trackers = new() { Name = "modulesTrackerBlock" };
    private readonly ToggleSwitch _udp443 = new() { Name = "modulesUdp443" };
    private readonly ToggleSwitch _threatProtection = new() { Name = "modulesThreatProtection" };
    private readonly ToggleSwitch _ipv6Guard = new() { Name = "modulesIpv6Guard" };
    private readonly ToggleSwitch _iranRouting = new() { Name = "modulesIranRouting" };
    private readonly ToggleSwitch _lanAccess = new() { Name = "modulesLanAccess" };
    private readonly ToggleSwitch _systemProxy = new() { Name = "modulesSystemProxy" };
    private readonly ToggleSwitch[] _extraToggles;
    private readonly TextBlock[] _extraBadges;
    private readonly TextBlock _error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<DesktopConnectionModule, TextBlock> _badges = [];
    private readonly Dictionary<DesktopConnectionModule, ToggleSwitch> _switches;
    private readonly TextBlock _active = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _automaticCheck = new()
    {
        Name = "modulesAutomaticCheckStatus", TextWrapping = TextWrapping.Wrap, Classes = { "DicodeCaption" },
    };
    private readonly TextBlock _routeHistoryTitle = new()
    {
        Name = "modulesRouteHistoryHeading", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold,
    };
    private readonly TextBlock _routeHistoryDescription = new()
    {
        Name = "modulesRouteHistoryDescription", TextWrapping = TextWrapping.Wrap, Classes = { "DicodeCaption" },
    };
    private readonly Button _clearRouteHistory = new() { Name = "modulesClearRouteHistory", IsEnabled = false };
    private readonly StackPanel _routeHistory = new() { Name = "modulesRouteHistory", Spacing = 5 };
    private DesktopModuleCapability _capability = new(null, null, false, false, Unknown: true);
    private bool _syncing;
    private (DesktopModulePreferenceVersion Saved, DesktopSmartEnginePreferences Previous)? _undo;
    private DesktopModuleRouteObservation _qualifiedRoute;
    private long _capabilityRequest;

    private sealed record DisplayedProposal(
        DesktopModuleRouteObservation Route, DesktopModuleCapability Capability,
        DesktopModulePreferenceVersion Baseline, DesktopSmartEngineProposal Preview);

    private DesktopModuleRouteObservation SelectedRoute => DesktopModuleRouteObservation.Capture(_config);

    private static bool IsCurrentRoute(DesktopModuleRouteObservation route) => route.IsCurrent(AppManager.Instance.Config);

    private DesktopModuleCapability CurrentCapability =>
        IsCurrentRoute(_qualifiedRoute)
            ? WithCurrentMeasurement(_qualifiedRoute, _capability)
            : new(null, null, SelectedRoute.Tun, false, Unknown: true);

    private static DesktopModuleCapability WithCurrentMeasurement(
        DesktopModuleRouteObservation route, DesktopModuleCapability capability) =>
        capability with
        {
            RouteMeasurementReady = !capability.Unknown && capability.Core is { } core &&
                CoreManager.Instance.HasConfirmedAutomaticCheckRoute(route, core),
        };

    public ConnectionModulesView(Config config, CheckBox basicCheck, TextBlock basicCheckDetails)
    {
        _config = config;
        _basicCheck = basicCheck;
        _basicCheckDetails = basicCheckDetails;
        _basicCheck.Content = _basicCheckCaption;
        _switches = new()
        {
            [DesktopConnectionModule.Advertising] = _adBlock, [DesktopConnectionModule.Tracking] = _trackers,
            [DesktopConnectionModule.RouteCheck] = _routeCheck, [DesktopConnectionModule.Udp443] = _udp443,
        };
        _extraToggles = [_threatProtection, _ipv6Guard, _iranRouting, _lanAccess];
        _extraBadges = Enumerable.Range(0, 4).Select(_ => new TextBlock { TextWrapping = TextWrapping.Wrap, Classes = { "DicodeCaption" }, Opacity = 0.82 }).ToArray();
        var title = Text("ماژول‌ها", "Modules", 22);
        title.FontWeight = FontWeight.SemiBold;
        var locationLab = new Button
        {
            Name = "modulesLocationLab",
            IsEnabled = _modules.CanOpenLocalLab,
            Content = FoxUi.T("باز کردن آزمایشگاه موقعیت", "Open location lab"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        locationLab.Click += async (_, _) =>
        {
            if (locationLab.IsEnabled && TopLevel.GetTopLevel(this) is Window owner)
            {
                locationLab.IsEnabled = false;
                try
                {
                    await _modules.OpenLocalLabAsync(submit => new LocationSimulationWindow(submit).ShowDialog(owner));
                }
                finally { locationLab.IsEnabled = _modules.CanOpenLocalLab; }
            }
        };
        var search = new TextBox { Name = "modulesSearch", PlaceholderText = FoxUi.T("جست‌وجوی ماژول‌ها", "Search modules"), MaxLength = 100 };
        var filters = new ComboBox { Name = "modulesFilter", MinHeight = 38 };
        filters.ItemsSource = new[] { FoxUi.T("همه وضعیت‌ها", "All statuses"), FoxUi.T("سازگار با مسیر انتخابی", "Compatible with route"), FoxUi.T("فعال‌شده‌ها", "Enabled only") };
        filters.SelectedIndex = 0;
        var categoryFilter = "all";
        var categoryChips = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
        var chipDefinitions = new (string Key, string Fa, string En)[]
        {
            ("all", "همه", "All"),
            ("security", "امنیت", "Security"),
            ("connection", "اتصال", "Connection"),
            ("updates", "بروزرسانی هسته‌ها", "Core updates"),
            ("smart", "هوشمند", "Smart"),
            ("tools", "ابزارها", "Tools"),
        };
        var chipButtons = new List<(string Key, Button Button)>();
        var refresh = new Button { Name = "modulesRefresh", Content = FoxUi.T("به‌روزرسانی وضعیت", "Refresh status") };
        Avalonia.Automation.AutomationProperties.SetName(search, search.PlaceholderText);
        Avalonia.Automation.AutomationProperties.SetName(filters, FoxUi.T("فیلتر ماژول‌ها", "Filter modules"));
        var smartProfiles = new (DesktopSmartEngineProfile Mode, string Name)[]
        {
            (DesktopSmartEngineProfile.Performance, FoxUi.T("کارایی", "Performance")),
            (DesktopSmartEngineProfile.Balanced, FoxUi.T("متعادل", "Balanced")),
            (DesktopSmartEngineProfile.Security, FoxUi.T("امنیت", "Security")),
            (DesktopSmartEngineProfile.Stability, FoxUi.T("پایداری", "Stability")),
            (DesktopSmartEngineProfile.Custom, FoxUi.T("سفارشی", "Custom")),
        };
        var smartMode = new ComboBox
        {
            Name = "modulesSmartProfile",
            MinHeight = 40,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            ItemsSource = smartProfiles.Select(profile => profile.Name).ToArray(),
            SelectedIndex = smartProfiles.Length - 1,
        };
        var smartSummary = new TextBlock { Name = "modulesSmartSummary", TextWrapping = TextWrapping.Wrap };
        var smartRows = new StackPanel { Name = "modulesSmartRows", Spacing = 6 };
        var smartApply = new Button
        {
            Name = "modulesSmartApply",
            Content = FoxUi.T("ذخیرهٔ پیشنهادهای نمایش‌داده‌شده", "Save displayed suggestions"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        Avalonia.Automation.AutomationProperties.SetName(smartApply, smartApply.Content?.ToString());
        var undo = new Button
        {
            Name = "modulesUndo", Content = FoxUi.T("بازگردانی آخرین تغییر", "Undo last change"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var smartResult = Text("", "");
        smartResult.Name = "modulesSmartResult";
        smartResult.IsVisible = false;
        Action? refreshUi = null;
        DisplayedProposal? displayed = null;
        CancellationTokenSource? activeApply = null;
        var smartCard = Card("◎", "پروفایل هوشمند", "Smart preset",
            "پیشنهاد آماده برای مسیر فعلی؛ تغییر فقط با ذخیره اعمال می‌شود.",
            "Preset suggestions for this route. Nothing changes until saved.",
            smartMode);
        ((StackPanel)smartCard.Child!).Children.Add(smartSummary);
        ((StackPanel)smartCard.Child!).Children.Add(smartRows);
        ((StackPanel)smartCard.Child!).Children.Add(smartApply);
        ((StackPanel)smartCard.Child!).Children.Add(undo);
        ((StackPanel)smartCard.Child!).Children.Add(smartResult);
        var privacyHeading = CategoryHeading("امنیت و حریم خصوصی", "Security & privacy");
        var routeHeading = CategoryHeading("اتصال و مسیریابی", "Connection & routing");
        var coreUpdatesHeading = CategoryHeading("بروزرسانی هسته‌ها و قوانین مسیر", "Core & routing updates");
        var smartHeading = CategoryHeading("هوشمند و بازیابی", "Smart & recovery");
        var toolsHeading = CategoryHeading("عیب‌یابی و ابزارها", "Diagnostics & tools");
        var empty = Text("ماژولی با این فیلتر پیدا نشد.", "No modules match these filters.");
        var privacy = new[]
        {
            Make(DesktopConnectionModule.Advertising, "⊘", "مسدودسازی تبلیغات", "Block ads",
                "تبلیغات آزاردهندهٔ داخل سایت‌ها و برنامه‌ها را بدون نیاز به افزونهٔ مرورگر حذف می‌کند.",
                "Removes banner and pop-up ads in websites and apps automatically."),
            Make(DesktopConnectionModule.Tracking, "◇", "ضدردیابی", "Anti-tracking",
                "جلوی ردیاب‌های تبلیغاتی و اسکریپت‌های جمع‌آوری اطلاعات شما را می‌گیرد.",
                "Stops analytics and tracking scripts from following your activity."),
        };
        var extraPrivacy = new[]
        {
            MakeExtra(0, _threatProtection, "◈", "محافظت تهدیدات", "Threat protection",
                "سایت‌های کلاهبرداری، بدافزار و ماینینگ مخرب را قبل از باز شدن مسدود می‌کند.",
                "Blocks phishing, malware, and cryptominer domains before they load.",
                () => _config.GuiItem.BlockThreatDomains, value => _config.GuiItem.BlockThreatDomains = value),
            MakeExtra(1, _ipv6Guard, "⛨", "محافظت نشت IPv6", "IPv6 leak guard",
                "در اینترنت‌هایی که IPv6 ناپایدار دارند، از لو رفتن آدرس واقعی شما جلوگیری می‌کند.",
                "Prevents your real IPv6 address from leaking outside the encrypted tunnel.",
                () => _config.GuiItem.ProtectIpv6Leak, value => _config.GuiItem.ProtectIpv6Leak = value),
        };
        var route = new[]
        {
            Make(DesktopConnectionModule.RouteCheck, "◎", "پینگ و لوکیشن خودکار", "Auto ping & location",
                "بلافاصله پس از اتصال، سرعت پاسخ (پینگ) و کشور IP شما را نمایش می‌دهد.",
                "Shows connection latency and active exit country right after connecting."),
            Make(DesktopConnectionModule.Udp443, "⇥", "مسدودسازی UDP/443", "Block UDP 443",
                "اگر صفحات وب با VPN دیر باز می‌شوند، این گزینه سرعت و پایداری مرورگرها را بهتر می‌کند.",
                "Improves web loading speed and stability by switching browser QUIC traffic to reliable TCP."),
        };
        var extraRoute = new[]
        {
            MakeExtra(2, _iranRouting, "⊕", "مسیریابی هوشمند ایران", "Iran smart routing",
                "بانک‌ها و سایت‌های ‎.ir‎ بدون نیاز به قطع VPN، مستقیم و با سرعت کامل باز می‌شوند.",
                "Opens local .ir websites and banks directly at full speed without disconnecting VPN.",
                () => _config.GuiItem.EnableIranSmartRouting, value => _config.GuiItem.EnableIranSmartRouting = value,
                alwaysAllowPreference: true),
            MakeExtra(3, _lanAccess, "⊞", "شبکه محلی (LAN)", "Local network (LAN)",
                "دسترسی به مودم، پرینتر و دستگاه‌های شبکهٔ خانگی هنگام روشن بودن VPN حفظ می‌شود.",
                "Keeps access to your router, printer, and home network devices while connected.",
                () => _config.GuiItem.AllowLocalNetworkAccess, value => _config.GuiItem.AllowLocalNetworkAccess = value,
                alwaysAllowPreference: true),
        };
        var systemProxyBadge = new TextBlock { Name = "modulesSystemProxyBadge", TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.78 };
        var systemProxyCard = Card("⇄", "پروکسی سیستم (به‌جای TUN)", "System proxy (without TUN)",
            "اگر بدون دسترسی ادمین/روت هستید، TUN را خاموش کرده و فقط پروکسی سیستم را فعال می‌کند.",
            "Turns off TUN and uses system proxy so everything works without administrator/root rights.",
            _systemProxy);
        ((StackPanel)systemProxyCard.Child!).Children.Add(systemProxyBadge);
        void UpdateSystemProxyBadge()
        {
            var on = _config.TunModeItem.UseSystemProxyMode;
            systemProxyBadge.Text = on
                ? FoxUi.T("روشن · پروکسی سیستم فعال (بدون نیاز به ادمین/روت)", "On · System proxy active (no admin/root needed)")
                : FoxUi.T("خاموش · حالت پیش‌فرض TUN", "Off · Default TUN mode");
        }
        UpdateSystemProxyBadge();
        var autoWarpSwitch = new ToggleSwitch { Name = "modulesAutoWarpFallback", IsChecked = _config.GuiItem.AutoWarpFallbackEnabled };
        var autoWarpBadge = new TextBlock { Name = "modulesAutoWarpFallbackBadge", TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.78 };
        void UpdateAutoWarpBadge() => autoWarpBadge.Text = _config.GuiItem.AutoWarpFallbackEnabled
            ? FoxUi.T("روشن · در مخابرات و ایرانسل هنگام اختلال، روباه و اتصال هوشمند خودکار از WARP استفاده می‌کنند",
                "On · Fox sign-in, Fox VPN & Smart Connect automatically use WARP when direct routes are blocked")
            : FoxUi.T("خاموش · فقط مسیر مستقیم یا سرور انتخابی", "Off · Direct route or selected profile only");
        UpdateAutoWarpBadge();
        autoWarpSwitch.IsCheckedChanged += async (_, _) =>
        {
            if (_syncing) return;
            _config.GuiItem.AutoWarpFallbackEnabled = autoWarpSwitch.IsChecked == true;
            UpdateAutoWarpBadge();
            await ConfigHandler.SaveConfig(_config);
        };
        var autoWarpCard = Card("⛨", "اتصال خودکار WARP (مخابرات و ایرانسل)", "Auto-WARP Fallback",
            "هنگام اختلال در روباه یا در دسترس نبودن سرورها، به‌صورت خودکار مسیر امن WARP را فعال می‌کند.",
            "Automatically switches Fox sign-in, Fox VPN, and Smart Connect to WARP fallback on strict ISPs.",
            new StackPanel { Spacing = 6, Children = { autoWarpSwitch, autoWarpBadge } });
        var warpEntryButton = new Button
        {
            Name = "modulesWarpEntry",
            Content = FoxUi.T("تنظیمات WARP / MASQUE و سایفون", "Configure WARP / MASQUE & Psiphon"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        warpEntryButton.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner && owner is MainWindow main)
                await new EntryHopWindow(main.ViewModel!).ShowDialog(owner);
        };
        var warpEntryCard = Card("☁", "ورودی WARP / MASQUE", "WARP / MASQUE entry",
            "برای شرایط سخت اینترنت: اتصال از مسیر Cloudflare MASQUE H3/H2، اسکن آی‌پی تمیز و زنجیرهٔ سایفون.",
            "For strict networks: connects via Cloudflare MASQUE H3/H2, clean-IP scan, and Psiphon CDN chain.",
            warpEntryButton);
        var quickCheckButton = new Button
        {
            Name = "modulesQuickHealthCheck",
            Content = FoxUi.T("بررسی فوری پینگ و لوکیشن اتصال", "Check active ping & location"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        quickCheckButton.Click += async (_, _) =>
        {
            if (CoreManager.Instance.IsRunning)
                await StatusBarViewModel.Instance.TestServerAvailability();
        };
        var quickCheckCard = Card("↻", "سنجش دستی سلامت اتصال", "Active connection probe",
            "با یک کلیک، سلامت، پینگ لحظه‌ای و کشور فعلی اتصال را دوباره بررسی می‌کند.",
            "Tests your live connection latency and exit country right now with one click.", quickCheckButton);
        var lab = Card("⌖", "آزمایشگاه تست GPS (محیط تست)", "GPS Test Sandbox",
            "یک صفحهٔ آزمایش داخلی برای تست و بررسی نمایش مختصات دلخواه قبل از استفاده.",
            "An internal sandbox page to test custom coordinates without touching real settings.", locationLab);
        var gpsToggle = new ToggleSwitch { Name = "modulesGpsSpoofingToggle" };
        var gpsMode = new ComboBox
        {
            Name = "modulesGpsSpoofingMode",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            ItemsSource = new[]
            {
                FoxUi.T("تطبیق خودکار با موقعیت IP خروج", "Sync with Exit IP Location"),
                FoxUi.T("شهر دلخواه / نقشهٔ آفلاین", "Custom City / Offline Map Picker"),
            },
            SelectedIndex = string.Equals(_config.GuiItem.GpsSpoofingMode, "custom", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
        };
        var gpsCoordsText = new TextBlock { Name = "modulesGpsCoords", TextWrapping = TextWrapping.Wrap, Classes = { "DicodeCaption" } };
        var gpsSyncBtn = new Button { Name = "modulesGpsSyncIp", Content = FoxUi.T("همگام‌سازی با IP خروج", "Sync Exit IP") };
        var gpsPickBtn = new Button { Name = "modulesGpsPickCustom", Content = FoxUi.T("انتخاب شهر / نقشه", "Pick city / map") };
        var gpsVerifyBtn = new Button { Name = "modulesGpsQuickVerify", Content = FoxUi.T("بررسی سریع GPS", "Quick verify") };
        var gpsGrantAccessBtn = new Button { Name = "modulesGpsGrantAccess", Content = FoxUi.T("درخواست دسترسی و اعمال به GPS سیستم", "Grant & Apply System GPS") };
        var gpsLaunchMapsBtn = new Button { Name = "modulesGpsLaunchMaps", Content = FoxUi.T("باز کردن Google Maps با GPS جعلی", "Launch Browser with Spoofed GPS") };
        var gpsActions = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { gpsSyncBtn, gpsPickBtn, gpsGrantAccessBtn, gpsVerifyBtn, gpsLaunchMapsBtn } };
        var gpsBody = new StackPanel { Spacing = 8, Children = { gpsToggle, gpsMode, gpsCoordsText, gpsActions } };
        var gpsSpoofingCard = Card("⌖", "تغییر موقعیت GPS سیستم و مرورگرها", "System & Browser GPS Spoofing",
            "موقعیت پیش‌فرض ویندوز، فایرفاکس، مرورگر داخلی و مرورگرهای کرومیوم را با کشور IP یا شهر دلخواه شما جایگزین می‌کند.",
            "Replaces Windows Default Location, Firefox, embedded browser & Chromium geolocation with your exit IP or custom city.",
            gpsBody);

        void RenderGpsSpoofing()
        {
            _syncing = true;
            try
            {
                gpsToggle.IsChecked = _config.GuiItem.GpsSpoofingEnabled;
                gpsMode.SelectedIndex = string.Equals(_config.GuiItem.GpsSpoofingMode, "custom", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
            finally { _syncing = false; }
            var coords = DesktopGpsSpoofingService.GetEffectiveCoordinates(_config);
            var consent = WindowsSystemLocationService.GetConsentStatus();
            var statusLabel = _config.GuiItem.GpsSpoofingEnabled
                ? FoxUi.T("فعال", "Active")
                : FoxUi.T("غیرفعال", "Off");
            var modeLabel = coords.Source == "custom"
                ? FoxUi.T("شهر سفارشی", "Custom")
                : FoxUi.T("IP خروج", "Exit IP");
            var osAccessText = consent.Supported
                ? (consent.UserConsentAllowed && consent.SystemConsentAllowed
                    ? FoxUi.T("دسترسی موقعیت ویندوز: مجاز", "Windows Location access: Allowed")
                    : FoxUi.T("دسترسی موقعیت ویندوز: نیازمند مجوز (دکمهٔ دسترسی را بزنید)", "Windows Location access: Needs permission"))
                : FoxUi.T("پوشش مرورگرها و پروفایل فایرفاکس", "Browsers & Firefox profiles covered");
            gpsCoordsText.Text = FoxUi.T(
                $"وضعیت: {statusLabel} ({modeLabel}) · {coords.Label} · \u2066{coords.Latitude:0.####}, {coords.Longitude:0.####}\u2069\n{osAccessText}",
                $"Status: {statusLabel} ({modeLabel}) · {coords.Label} · {coords.Latitude:0.####}, {coords.Longitude:0.####}\n{osAccessText}");
            gpsSyncBtn.IsEnabled = CoreManager.Instance.IsRunning;
        }

        gpsToggle.IsCheckedChanged += async (_, _) =>
        {
            if (_syncing) return;
            var next = gpsToggle.IsChecked == true;
            _config.GuiItem.GpsSpoofingEnabled = next;
            await ConfigHandler.SaveConfig(_config);
            if (next && string.Equals(_config.GuiItem.GpsSpoofingMode, "exit-ip", StringComparison.OrdinalIgnoreCase) && CoreManager.Instance.IsRunning)
                await DesktopGpsSpoofingService.SyncWithExitIpAsync(_config);
            else
                await DesktopGpsSpoofingService.ApplyAllOverridesAsync(_config, promptElevationIfNeeded: next);
            RenderGpsSpoofing();
        };
        gpsMode.SelectionChanged += async (_, _) =>
        {
            if (_syncing) return;
            var mode = gpsMode.SelectedIndex == 1 ? "custom" : "exit-ip";
            if (string.Equals(_config.GuiItem.GpsSpoofingMode, mode, StringComparison.OrdinalIgnoreCase)) return;
            _config.GuiItem.GpsSpoofingMode = mode;
            await ConfigHandler.SaveConfig(_config);
            if (_config.GuiItem.GpsSpoofingEnabled && mode == "exit-ip" && CoreManager.Instance.IsRunning)
                await DesktopGpsSpoofingService.SyncWithExitIpAsync(_config);
            else if (_config.GuiItem.GpsSpoofingEnabled)
                await DesktopGpsSpoofingService.ApplyAllOverridesAsync(_config, promptElevationIfNeeded: false);
            RenderGpsSpoofing();
        };
        gpsGrantAccessBtn.Click += async (_, _) =>
        {
            gpsGrantAccessBtn.IsEnabled = false;
            try
            {
                if (!_config.GuiItem.GpsSpoofingEnabled)
                {
                    _config.GuiItem.GpsSpoofingEnabled = true;
                    await ConfigHandler.SaveConfig(_config);
                }
                await DesktopGpsSpoofingService.GrantSystemLocationAccessAsync(_config);
                await DesktopGpsSpoofingService.ApplyAllOverridesAsync(_config, promptElevationIfNeeded: true);
                RenderGpsSpoofing();
            }
            finally { gpsGrantAccessBtn.IsEnabled = true; }
        };
        gpsSyncBtn.Click += async (_, _) =>
        {
            gpsSyncBtn.IsEnabled = false;
            try
            {
                var synced = await DesktopGpsSpoofingService.SyncWithExitIpAsync(_config);
                if (synced is null)
                {
                    gpsCoordsText.Text = FoxUi.T("ابتدا اتصال فعال برقرار کنید یا از حالت شهر سفارشی استفاده کنید.",
                        "Connect first to resolve Exit IP, or switch to Custom City mode.");
                    return;
                }
                RenderGpsSpoofing();
            }
            finally { gpsSyncBtn.IsEnabled = CoreManager.Instance.IsRunning; }
        };
        gpsPickBtn.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                await _modules.OpenLocalLabAsync(submit => new LocationSimulationWindow(submit, autoPreviewActive: false).ShowDialog(owner));
            RenderGpsSpoofing();
        };
        gpsVerifyBtn.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                await _modules.OpenLocalLabAsync(submit => new LocationSimulationWindow(submit, autoPreviewActive: true).ShowDialog(owner));
            RenderGpsSpoofing();
        };
        gpsLaunchMapsBtn.Click += async (_, _) =>
        {
            gpsLaunchMapsBtn.IsEnabled = false;
            try
            {
                if (string.Equals(_config.GuiItem.GpsSpoofingMode, "exit-ip", StringComparison.OrdinalIgnoreCase) && CoreManager.Instance.IsRunning)
                    await DesktopGpsSpoofingService.SyncWithExitIpAsync(_config);
                var result = await DesktopGpsSpoofingService.LaunchSpoofedMapsBrowserAsync(_config);
                if (!result.Success)
                {
                    gpsCoordsText.Text = result.ErrorCode == "browser_not_found"
                        ? FoxUi.T("مرورگر Chrome / Edge / Brave پیدا نشد.", "Chrome, Edge, or Brave browser was not found.")
                        : FoxUi.T("اجرای مرورگر با خطا روبرو شد.", "Failed to launch browser.");
                }
                else
                {
                    RenderGpsSpoofing();
                }
            }
            finally { gpsLaunchMapsBtn.IsEnabled = true; }
        };
        Action onGpsUpdated = () => Avalonia.Threading.Dispatcher.UIThread.Post(RenderGpsSpoofing);
        AttachedToVisualTree += (_, _) =>
        {
            DesktopGpsSpoofingService.SpoofingUpdated += onGpsUpdated;
            RenderGpsSpoofing();
        };
        DetachedFromVisualTree += (_, _) => DesktopGpsSpoofingService.SpoofingUpdated -= onGpsUpdated;
        var reportButton = new Button
        {
            Name = "modulesConnectionReport",
            IsEnabled = ConnectionReportSave.IsAvailable,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var report = Card("▤", "گزارش اتصال", "Connection report",
            "ذخیرهٔ نتایج اخیر بررسی اتصال در فایل ZIP بدون لاگ خام.",
            "Exports recent checks to ZIP without raw logs or accounts.", reportButton);
        const string reportCaption = "DicodeLoc.DicodeExportConnectionReport";
        reportButton.Bind(Button.ContentProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(reportCaption));
        reportButton.Bind(Avalonia.Automation.AutomationProperties.NameProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(reportCaption));
        reportButton.Click += async (_, _) => await ConnectionReportSave.SaveAsync(reportButton);

        var primaryLifecycle = BuildPrimaryLifecycleCard();
        var structure = BuildConfigStructureCard();
        var exceptions = BuildManagedFilterExceptionsCard();
        var coreUpdatesCard = BuildCoreStoreCard();
        Border? recovery = null;
        recovery = BuildModuleRecoveryCard(UpdateAndFilter);
        var filterRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(filters, 0);
        Grid.SetColumn(refresh, 1);
        filterRow.Children.Add(filters);
        filterRow.Children.Add(refresh);
        var stack = new StackPanel { MaxWidth = 740, Spacing = 8, Margin = new Thickness(4, 6, 8, 12),
            Children = { title, _active, search, categoryChips, filterRow, privacyHeading } };
        foreach (var card in privacy) stack.Children.Add(card.Card);
        foreach (var card in extraPrivacy) stack.Children.Add(card.Card);
        stack.Children.Add(exceptions);
        stack.Children.Add(routeHeading);
        foreach (var card in route) stack.Children.Add(card.Card);
        stack.Children.Add(systemProxyCard);
        stack.Children.Add(autoWarpCard);
        stack.Children.Add(warpEntryCard);
        foreach (var card in extraRoute) stack.Children.Add(card.Card);
        stack.Children.Add(coreUpdatesHeading);
        stack.Children.Add(coreUpdatesCard);
        stack.Children.Add(smartHeading);
        stack.Children.Add(smartCard);
        if (recovery is not null) stack.Children.Add(recovery);
        stack.Children.Add(toolsHeading);
        stack.Children.Add(quickCheckCard);
        stack.Children.Add(primaryLifecycle);
        stack.Children.Add(report);
        stack.Children.Add(structure);
        stack.Children.Add(gpsSpoofingCard);
        stack.Children.Add(lab);
        stack.Children.Add(empty);
        stack.Children.Add(_error);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = stack,
        };

        void UpdateCategoryChips()
        {
            foreach (var (key, button) in chipButtons)
            {
                var selected = string.Equals(key, categoryFilter, StringComparison.Ordinal);
                button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
                button.Opacity = selected ? 1.0 : 0.78;
                button.BorderThickness = new Thickness(selected ? 1.5 : 1);
                if (selected)
                {
                    button.Bind(Button.BackgroundProperty, button.GetResourceObservable("DicodeSelection"));
                    button.Bind(Button.BorderBrushProperty, button.GetResourceObservable("DicodeAccentOutline"));
                }
                else
                {
                    button.Bind(Button.BackgroundProperty, button.GetResourceObservable("DicodeSurfaceElevated"));
                    button.Bind(Button.BorderBrushProperty, button.GetResourceObservable("DicodeBorder"));
                }
            }
        }
        foreach (var (key, fa, en) in chipDefinitions)
        {
            var chip = new Button
            {
                Name = $"modulesCat_{key}",
                Content = FoxUi.T(fa, en),
                Padding = new Thickness(12, 6),
                MinHeight = 34,
                CornerRadius = new CornerRadius(12),
            };
            chip.Click += (_, _) =>
            {
                categoryFilter = key;
                UpdateCategoryChips();
                Filter();
            };
            if (key == "updates")
            {
                _selectUpdatesCategory = () =>
                {
                    categoryFilter = "updates";
                    UpdateCategoryChips();
                    Filter();
                };
            }
            chipButtons.Add((key, chip));
            categoryChips.Children.Add(chip);
        }
        UpdateCategoryChips();

        _error.Text = FoxUi.T("ذخیرهٔ تنظیمات انجام نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
        void Filter()
        {
            var query = SearchKey(search.Text);
            bool InCat(string cat) => categoryFilter == "all" || categoryFilter == cat;
            foreach (var item in privacy)
                item.Card.IsVisible = InCat("security") &&
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => CurrentCapability.Evaluate(item.Id) is var availability &&
                            (DesktopModuleCapability.AllowsPreference(availability) ||
                                availability == DesktopModuleCompatibility.AlreadyEnforced),
                        2 => Read(item.Id),
                        _ => true,
                    });
            foreach (var item in route)
                item.Card.IsVisible = InCat("connection") &&
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => CurrentCapability.Evaluate(item.Id) is var availability &&
                            (DesktopModuleCapability.AllowsPreference(availability) ||
                                availability == DesktopModuleCompatibility.AlreadyEnforced),
                        2 => Read(item.Id),
                        _ => true,
                    });
            foreach (var item in extraPrivacy)
                item.Card.IsVisible = InCat("security") &&
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => CurrentCapability.Evaluate(DesktopConnectionModule.Advertising) == DesktopModuleCompatibility.Supported,
                        2 => item.Read(),
                        _ => true,
                    });
            foreach (var item in extraRoute)
                item.Card.IsVisible = InCat("connection") &&
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => CurrentCapability.Evaluate(DesktopConnectionModule.Advertising) == DesktopModuleCompatibility.Supported,
                        2 => item.Read(),
                        _ => true,
                    });
            systemProxyCard.IsVisible = InCat("connection") &&
                (filters.SelectedIndex != 2 || _config.TunModeItem.UseSystemProxyMode) &&
                (query.Length == 0 || SearchKey("پروکسی سیستم tun بدون ادمین روت لینوکس system proxy root admin linux")
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
            autoWarpCard.IsVisible = InCat("connection") &&
                (filters.SelectedIndex != 2 || _config.GuiItem.AutoWarpFallbackEnabled) &&
                (query.Length == 0 || SearchKey("وارپ خودکار مخابرات ایرانسل روباه پشتیبان auto warp fallback fox mokhaberat irancell")
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
            warpEntryCard.IsVisible = InCat("connection") &&
                (filters.SelectedIndex != 2 || _config.EntryHopItem.Enabled) &&
                (query.Length == 0 || SearchKey("warp aether masque h3 h2 psiphon cdn fronting obfs scan سایفون وارپ")
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
            exceptions.IsVisible = InCat("security") &&
                (filters.SelectedIndex != 2 || _config.GuiItem.ReadModulePreferences().ManagedFilterExceptions != 0) &&
                (filters.SelectedIndex != 1 || CurrentCapability.Evaluate(DesktopConnectionModule.Advertising) == DesktopModuleCompatibility.Supported ||
                    CurrentCapability.Evaluate(DesktopConnectionModule.Tracking) == DesktopModuleCompatibility.Supported) &&
                (query.Length == 0 || SearchKey("استثناهای مسدودسازی تبلیغات و ردیاب‌ها filter exceptions advertising trackers")
                    .Contains(query, StringComparison.OrdinalIgnoreCase));
            privacyHeading.IsVisible = exceptions.IsVisible || privacy.Any(item => item.Card.IsVisible) || extraPrivacy.Any(item => item.Card.IsVisible);
            routeHeading.IsVisible = systemProxyCard.IsVisible || autoWarpCard.IsVisible || warpEntryCard.IsVisible || route.Any(item => item.Card.IsVisible) || extraRoute.Any(item => item.Card.IsVisible);
            coreUpdatesCard.IsVisible = InCat("updates") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("بروزرسانی هسته xray sing-box aether usque mihomo geoip geosite core updates routing").Contains(query, StringComparison.OrdinalIgnoreCase));
            coreUpdatesHeading.IsVisible = coreUpdatesCard.IsVisible;
            smartCard.IsVisible = InCat("smart") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("پیشنهاد هوشمند smart preset profile").Contains(query, StringComparison.OrdinalIgnoreCase));
            if (recovery is not null) recovery.IsVisible = InCat("smart") && filters.SelectedIndex == 0 &&
                (query.Length == 0 || SearchKey("بازیابی ذخیره نقطه بازگشت module settings recovery checkpoint").Contains(query, StringComparison.OrdinalIgnoreCase));
            smartHeading.IsVisible = smartCard.IsVisible || recovery?.IsVisible == true;
            quickCheckCard.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("سنجش فوری سلامت پینگ لوکیشن active probe health ping location").Contains(query, StringComparison.OrdinalIgnoreCase));
            gpsSpoofingCard.IsVisible = InCat("tools") &&
                (filters.SelectedIndex != 2 || _config.GuiItem.GpsSpoofingEnabled) &&
                (query.Length == 0 || SearchKey("تغییر موقعیت جعل gps spoof geolocation exit ip map نقشه").Contains(query, StringComparison.OrdinalIgnoreCase));
            lab.IsVisible = InCat("tools") && filters.SelectedIndex == 0 &&
                (query.Length == 0 || SearchKey("آزمایشگاه تست GPS Test Sandbox Location lab").Contains(query, StringComparison.OrdinalIgnoreCase));
            primaryLifecycle.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("وضعیت محلی هسته عیب یابی core health local lifecycle troubleshoot").Contains(query, StringComparison.OrdinalIgnoreCase));
            report.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("گزارش اتصال عیب یابی connection diagnostics report").Contains(query, StringComparison.OrdinalIgnoreCase));
            structure.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("بررسی ساختار کانفیگ JSON configuration structure check").Contains(query, StringComparison.OrdinalIgnoreCase));
            toolsHeading.IsVisible = quickCheckCard.IsVisible || gpsSpoofingCard.IsVisible || lab.IsVisible || primaryLifecycle.IsVisible || report.IsVisible || structure.IsVisible;
            empty.IsVisible = !privacyHeading.IsVisible && !routeHeading.IsVisible && !coreUpdatesHeading.IsVisible && !smartHeading.IsVisible && !toolsHeading.IsVisible;
        }

        (Border Card, string Search, Func<bool> Read) MakeExtra(int badgeIndex, ToggleSwitch toggle, string icon,
            string fa, string en, string faInfo, string enInfo, Func<bool> getter, Action<bool> setter,
            bool alwaysAllowPreference = false)
        {
            var badge = _extraBadges[badgeIndex];
            var card = Card(icon, fa, en, faInfo, enInfo, toggle);
            ((StackPanel)card.Child!).Children.Add(badge);
            toggle.IsCheckedChanged += async (_, _) =>
            {
                if (_syncing) return;
                var next = toggle.IsChecked == true;
                if (getter() == next) return;
                if (!alwaysAllowPreference)
                {
                    if (CurrentCapability.Unknown)
                        await RefreshCapability();
                    if (next && !DesktopModuleCapability.AllowsPreference(CurrentCapability.Evaluate(DesktopConnectionModule.Advertising)))
                    {
                        _syncing = true;
                        toggle.IsChecked = false;
                        _syncing = false;
                        return;
                    }
                }
                setter(next);
                await ConfigHandler.SaveConfig(_config);
                refreshUi?.Invoke();
                if (CoreManager.Instance.IsRunning)
                    StatusBarViewModel.Instance.ReloadRequested.Publish();
            };
            return (card, SearchKey($"{fa} {en} {faInfo} {enInfo}"), getter);
        }

        (DesktopConnectionModule Id, Border Card, string Search) Make(DesktopConnectionModule id, string icon,
            string fa, string en, string faInfo, string enInfo)
        {
            var badge = new TextBlock { Name = $"modulesStatus{id}", TextWrapping = TextWrapping.Wrap, Classes = { "DicodeCaption" } };
            _badges[id] = badge;
            var card = Card(icon, fa, en, faInfo, enInfo, _switches[id]);
            var content = (StackPanel)card.Child!;
            content.Children.Add(badge);
            if (id == DesktopConnectionModule.RouteCheck)
            {
                content.Children.Add(_automaticCheck);
                Avalonia.Automation.AutomationProperties.SetHeadingLevel(_routeHistoryTitle, 3);
                content.Children.Add(_routeHistoryTitle);
                content.Children.Add(_routeHistoryDescription);
                content.Children.Add(_routeHistory);
                _clearRouteHistory.Click += (_, _) =>
                {
                    _modules.ClearRecentRouteChecks();
                    UpdateRouteHistory();
                };
                content.Children.Add(_clearRouteHistory);
            }
            return (id, card, SearchKey($"{fa} {en} {faInfo} {enInfo}"));
        }

        void UpdateAndFilter()
        {
            UpdateStatus();
            Filter();
            smartMode.IsEnabled = refresh.IsEnabled = !_syncing;

            var index = smartMode.SelectedIndex;
            var mode = index >= 0 && index < smartProfiles.Length ? smartProfiles[index].Mode : DesktopSmartEngineProfile.Custom;
            var baseline = _config.GuiItem.ReadModulePreferences();
            var capability = CurrentCapability;
            var preview = DesktopSmartEnginePlanner.Preview(mode, baseline.Values, capability);
            displayed = new(SelectedRoute, capability, baseline, preview);
            smartApply.IsEnabled = !_syncing && preview.Rows.Any(row => row.EligibleChange.HasValue);
            undo.IsEnabled = !_syncing && _undo is { } history && ReferenceEquals(history.Saved, baseline);

            smartSummary.Text = preview.Rows.Any(row => row.EligibleChange.HasValue)
                ? FoxUi.T("پیشنهادهای قابل تغییر برای مسیر بررسی‌شده. وضعیت فعلی اتصال اندازه‌گیری نشده است.",
                    "Suggestions available for the checked route. Current connection effects have not been measured.")
                : FoxUi.T("برای مسیر بررسی‌شده تغییری پیشنهاد نمی‌شود.", "No changes are suggested for the checked route.");
            smartRows.Children.Clear();
            foreach (var row in preview.Rows)
            {
                var line = new TextBlock
                {
                    Name = $"modulesSmart{row.Module}",
                    Text = FormatSmartRow(row),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                };
                smartRows.Children.Add(line);
            }
        }
        refreshUi = UpdateAndFilter;

        async Task RefreshAndUpdate()
        {
            if (_syncing) return;
            var task = RefreshCapability();
            UpdateAndFilter();
            await task;
            UpdateAndFilter();
        }

        search.TextChanged += (_, _) => Filter();
        filters.SelectionChanged += (_, _) => Filter();
        smartMode.SelectionChanged += async (_, _) =>
        {
            smartResult.IsVisible = false;
            await RefreshAndUpdate();
        };
        smartApply.Click += async (_, _) =>
        {
            // Capture the exact rendered plan before any UI refresh or asynchronous lookup.
            if (_syncing || !smartApply.IsEnabled || displayed is not { } accepted ||
                !accepted.Preview.Rows.Any(row => row.EligibleChange.HasValue))
                return;

            _syncing = true;
            using var cancel = new CancellationTokenSource();
            activeApply = cancel;
            UpdateAndFilter();
            var saved = false;
            var changed = false;
            try
            {
                bool SameSelection() => !cancel.IsCancellationRequested && IsCurrentRoute(accepted.Route);
                async Task<bool> IsStillQualified()
                {
                    if (!SameSelection()) return false;
                    DesktopModuleCapability fresh;
                    try
                    {
                        fresh = await ReadCapability(accepted.Route)
                            .WaitAsync(TimeSpan.FromSeconds(3), cancel.Token).ConfigureAwait(false);
                    }
                    catch (TimeoutException) { return false; }
                    catch (OperationCanceledException) { return false; }
                    return SameSelection() && fresh == accepted.Capability &&
                        DesktopSmartEnginePlanner.Preview(accepted.Preview.Profile, accepted.Baseline.Values, fresh)
                            .Rows.SequenceEqual(accepted.Preview.Rows);
                }

                bool SameBaseline() => ReferenceEquals(accepted.Baseline, _config.GuiItem.ReadModulePreferences());
                if (SameBaseline() && await IsStillQualified())
                {
                    var choices = accepted.Baseline.Values;
                    foreach (var row in accepted.Preview.Rows)
                        if (row.EligibleChange is { } value && DesktopModuleCapability.AllowsPreference(row.Compatibility))
                            choices = _modules.ApplyChoice(choices, row.Module, value);

                    var commit = await ConfigHandler.CommitDesktopModulePreferences(
                        _config, accepted.Baseline, choices, accepted.Capability, SameSelection, cancel.Token, IsStillQualified);
                    saved = commit is not null;
                    if (commit is not null) _undo = (commit, accepted.Baseline.Values);
                }
                changed = !saved && (!SameBaseline() || !await IsStillQualified());
            }
            finally
            {
                activeApply = null;
                if (!cancel.IsCancellationRequested)
                {
                    await RefreshCapability();
                    SyncControls();
                    smartResult.Text = saved
                        ? FoxUi.T("پیشنهادها ذخیره شدند؛ اتصال فعلی تغییری نکرد.", "Suggestions saved; the current connection was not changed.")
                        : changed
                            ? FoxUi.T("مسیر یا تنظیمات تغییر کرده است. پیش‌نمایش تازه را بررسی کنید.", "The route or preferences changed. Review the refreshed preview.")
                            : FoxUi.T("تنظیمات ذخیره نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
                    smartResult.IsVisible = true;
                }
                _syncing = false;
                UpdateAndFilter();
            }
        };
        undo.Click += async (_, _) =>
        {
            if (_syncing || _undo is not { } entry ||
                !ReferenceEquals(entry.Saved, _config.GuiItem.ReadModulePreferences())) return;
            _syncing = true;
            UpdateAndFilter();
            try
            {
                var restored = await ConfigHandler.CommitDesktopModulePreferences(
                    _config, entry.Saved, entry.Previous, route: null);
                if (restored is not null) _undo = null;
                smartResult.Text = restored is not null
                    ? FoxUi.T("آخرین تغییر برگردانده شد؛ اتصال فعلی تغییری نکرد.", "Last change undone; the current connection was not changed.")
                    : FoxUi.T("بازگردانی انجام نشد. وضعیت تازه را بررسی کنید.", "Undo did not complete. Review the current settings.");
                smartResult.IsVisible = true;
            }
            finally
            {
                SyncControls();
                _syncing = false;
                UpdateAndFilter();
            }
        };
        IDisposable? statusLocale = null;
        AttachedToVisualTree += (_, _) => statusLocale ??= DesktopLiveLanguage.WatchCaptions(this, UpdateStatus);
        DetachedFromVisualTree += (_, _) =>
        {
            statusLocale?.Dispose();
            statusLocale = null;
            activeApply?.Cancel();
        };
        _refreshCapabilityUi = RefreshAndUpdate;
        refresh.Click += async (_, _) => await RefreshAndUpdate();
        AttachedToVisualTree += async (_, _) => await RefreshAndUpdate();
        foreach (var (module, control) in _switches)
            control.IsCheckedChanged += async (_, _) => await Change(module, control.IsChecked == true, UpdateAndFilter);
        _basicCheck.IsCheckedChanged += async (_, _) => await Change(DesktopConnectionModule.RouteCheck, _basicCheck.IsChecked == true, UpdateAndFilter);
        _systemProxy.IsCheckedChanged += async (_, _) =>
        {
            if (_syncing) return;
            var useSysProxy = _systemProxy.IsChecked == true;
            if (_config.TunModeItem.UseSystemProxyMode == useSysProxy) return;
            _config.TunModeItem.UseSystemProxyMode = useSysProxy;
            _config.TunModeItem.EnableTun = !useSysProxy;
            _config.SystemProxyItem.SysProxyType = useSysProxy ? ESysProxyType.ForcedChange : ESysProxyType.ForcedClear;
            StatusBarViewModel.Instance.EnableTun = !useSysProxy;
            StatusBarViewModel.Instance.SystemProxySelected = (int)_config.SystemProxyItem.SysProxyType;
            await ConfigHandler.SaveConfig(_config);
            UpdateSystemProxyBadge();
            await RefreshAndUpdate();
            if (CoreManager.Instance.IsRunning)
                StatusBarViewModel.Instance.ReloadRequested.Publish();
        };
        _syncing = true;
        SyncControls();
        _syncing = false;
        UpdateAndFilter();
    }

    internal Task RefreshForBasicSettingsAsync() => _refreshCapabilityUi();

    private async Task RefreshCapability()
    {
        var route = SelectedRoute;
        var tun = route.Tun;
        var request = ++_capabilityRequest;
        _qualifiedRoute = route;
        _capability = new(null, null, tun, false, Unknown: true);
        var capability = await ReadCapability(route);
        if (request == _capabilityRequest && IsCurrentRoute(route))
            _capability = capability;
    }

    private static async Task<DesktopModuleCapability> ReadCapability(DesktopModuleRouteObservation route)
    {
        var selected = route.Selected;
        var tun = route.Tun;
        if (!IsCurrentRoute(route)) return new(null, null, tun, false, Unknown: true);
        try
        {
            if (string.IsNullOrEmpty(selected))
                return new(null, null, tun, false);
            var app = AppManager.Instance;
            var item = await app.GetProfileItem(selected).ConfigureAwait(false);
            if (item is null)
                return new(null, null, tun, false, Unknown: true);
            var core = app.GetCoreType(item, item.ConfigType);
            var template = core is ECoreType.Xray or ECoreType.sing_box
                ? await app.GetFullConfigTemplateItem(core).ConfigureAwait(false) : null;
            if (app.GetCoreType(item, item.ConfigType) == core && IsCurrentRoute(route))
                return WithCurrentMeasurement(route, new(item.ConfigType, core, tun,
                    template is { Enabled: true } && !string.IsNullOrWhiteSpace(tun ? template.TunConfig : template.Config),
                    ManagedElsewhere: false,
                    TunPermission: tun && OperatingSystem.IsWindows() ? Utils.IsAdministrator() : null));
        }
        catch (Exception)
        {
            // A missing/inaccessible profile store is not a supported path.
        }
        return new(null, null, tun, false, Unknown: true);
    }

    private bool Read(DesktopConnectionModule module) => _config.GuiItem.ReadModulePreferences().Values.Get(module);

    private void UpdateStatus()
    {
        _active.Text = CoreManager.Instance.IsRunning
            ? FoxUi.T("در آخرین بررسی اتصال فعال بود. اثر ماژول‌ها روی آن تأیید نشده؛ ذخیره اتصال را قطع نمی‌کند.",
                "At last check the current connection was running. Effective module rules have not been verified; saving does not restart it.")
            : FoxUi.T("اتصال فعال نیست. تنظیم‌ها مربوط به اتصال سازگار بعدی‌اند.",
                "No active connection. Preferences apply to the next compatible connection.");
        _automaticCheck.Text = FoxUi.T("آخرین بررسی خودکار هنگام به‌روزرسانی وضعیت: ", "Last automatic check at refresh: ")
            + (ConnectionHandler.ReadAutomaticRouteCheckStatus() switch
            {
                AutomaticRouteCheckStatus.NoActiveConnection => FoxUi.T("اتصال فعالی وجود نداشت.", "No active connection."),
                AutomaticRouteCheckStatus.Replied => FoxUi.T("مسیر به بررسی پاسخ داد.", "The route responded to the check."),
                AutomaticRouteCheckStatus.NoResult => FoxUi.T("بررسی نتیجه‌ای نداشت.", "The check returned no result."),
                AutomaticRouteCheckStatus.Cancelled => FoxUi.T("بررسی لغو شد.", "The check was cancelled."),
                AutomaticRouteCheckStatus.Error => FoxUi.T("بررسی کامل نشد.", "The check did not complete."),
                _ => FoxUi.T("برای این اتصال هنوز نتیجه‌ای ثبت نشده است.", "No completed check for this connection."),
            });
        UpdateRouteHistory();
        var filterStartup = CoreManager.Instance.ReadManagedFilterStartup();
        foreach (var (module, badge) in _badges)
        {
            var compatibility = CurrentCapability.Evaluate(module);
            var reason = module == DesktopConnectionModule.RouteCheck && compatibility == DesktopModuleCompatibility.Supported
                ? FoxUi.T("در این اتصال آمادهٔ سنجش بود.", "Ready on current connection.")
                : CapabilityReason(compatibility);
            var saved = Read(module);
            badge.Text = (saved ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off")) + " · " + reason;
            if (module == DesktopConnectionModule.Advertising)
                badge.Text += "\n" + FilterStartupDetails(filterStartup.Advertising, saved, advertising: true);
            if (module == DesktopConnectionModule.Tracking)
                badge.Text += "\n" + FilterStartupDetails(filterStartup.Tracking, saved, advertising: false);
            if (module == DesktopConnectionModule.Udp443)
                badge.Text += "\n" + UdpStartupDetails(filterStartup.Udp443, saved);
            var canToggle = !_syncing && (saved || DesktopModuleCapability.AllowsPreference(compatibility));
            _switches[module].IsEnabled = canToggle;
            if (module == DesktopConnectionModule.RouteCheck)
                UpdateBasicRouteCheck(canToggle, reason);
        }
        var extraStates = new[]
        {
            _config.GuiItem.BlockThreatDomains,
            _config.GuiItem.ProtectIpv6Leak,
            _config.GuiItem.EnableIranSmartRouting,
            _config.GuiItem.AllowLocalNetworkAccess,
        };
        var extraCompat = CurrentCapability.Evaluate(DesktopConnectionModule.Advertising);
        var extraReason = CapabilityReason(extraCompat);
        var selectedId = SelectedRoute.Selected;
        var selectedNode = !string.IsNullOrEmpty(selectedId)
            ? AppManager.Instance.GetProfileItem(selectedId).GetAwaiter().GetResult()
            : null;
        var isFoxRoute = selectedNode is not null && DesktopModuleManager.IsManagedFox(selectedNode);
        for (var i = 0; i < _extraToggles.Length; i++)
        {
            var saved = extraStates[i];
            // Iran smart routing and LAN access apply across standard, system proxy, and Fox modes without requiring root/TUN filter support.
            var alwaysReady = i is 2 or 3;
            _extraToggles[i].IsEnabled = !_syncing && (alwaysReady || saved || extraCompat == DesktopModuleCompatibility.Supported);
            _extraBadges[i].Text = alwaysReady
                ? (i == 2 && isFoxRoute
                    ? (saved
                        ? FoxUi.T("روشن · در حالت روباه برای حفظ لوکیشن، بایپس ایران غیرفعال است و در سایر پروفایل‌ها اعمال می‌شود",
                            "On · Bypassed on Fox to protect exit location; active on all other profiles")
                        : FoxUi.T("خاموش · همهٔ ترافیک از مسیر روباه عبور می‌کند",
                            "Off · All traffic follows the active Fox route"))
                    : (saved
                        ? FoxUi.T("روشن · در اتصال‌های بعدی مسیر مستقیم اعمال می‌شود", "On · Direct bypass rules apply on active and next connections")
                        : FoxUi.T("خاموش · همهٔ ترافیک از مسیر VPN عبور می‌کند", "Off · All traffic follows the active VPN route")))
                : (saved ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off")) + " · " + extraReason;
        }
    }

    private static string FilterStartupDetails(DesktopManagedFilterConfiguration startup, bool saved, bool advertising)
    {
        var details = FoxUi.T("در آخرین به‌روزرسانی وضعیت: ", "At last refresh: ") + (startup switch
        {
            DesktopManagedFilterConfiguration.RuleIncluded when advertising => FoxUi.T(
                "قانون تبلیغات در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The advertising rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.RuleIncluded => FoxUi.T(
                "قانون ردیاب در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The tracking rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.AllFamiliesExcepted when advertising => FoxUi.T(
                "هنگام اتصال همهٔ خانواده‌های تبلیغاتی در فهرست استثنا بودند؛ قانون تبلیغات اضافه نشد.",
                "At startup, all advertising families were excepted; no rule was added."),
            DesktopManagedFilterConfiguration.AllFamiliesExcepted => FoxUi.T(
                "هنگام اتصال همهٔ خانواده‌ها در فهرست استثنا بودند؛ قانون ردیاب اضافه نشد.",
                "At startup, all tracker families were excepted; no rule was added."),
            DesktopManagedFilterConfiguration.NotRequested =>
                FoxUi.T("هنگام اتصال این گزینه خاموش بود.", "This preference was off at startup."),
            _ when advertising => FoxUi.T("وضعیت قانون تبلیغات تأیید نشد.", "The advertising rule was unverified."),
            _ => FoxUi.T("وضعیت قانون ردیاب تأیید نشد.", "The tracking rule was unverified."),
        });

        if (startup != DesktopManagedFilterConfiguration.Unknown &&
            saved != (startup != DesktopManagedFilterConfiguration.NotRequested))
            details += " " + FoxUi.T("تغییر ذخیره‌شده در اتصال سازگار بعدی اعمال می‌شود.",
                "The saved change applies on the next compatible connection.");
        return details;
    }

    private static string UdpStartupDetails(DesktopManagedFilterConfiguration startup, bool saved)
    {
        var details = FoxUi.T("در آخرین به‌روزرسانی وضعیت: ", "At last refresh: ") + (startup switch
        {
            DesktopManagedFilterConfiguration.RuleIncluded => FoxUi.T(
                "قانون UDP/443 در کانفیگ آغاز این اتصال بود؛ مسدودشدن ترافیک آزمایش نشده.",
                "The UDP/443 rule was in this connection's startup config; traffic blocking was not tested."),
            DesktopManagedFilterConfiguration.NotRequested => FoxUi.T(
                "هنگام اتصال این تنظیم خاموش بود.", "This preference was off at startup."),
            _ => FoxUi.T("وضعیت قانون UDP/443 برنامه تأیید نشد.", "The app's UDP/443 rule was unverified."),
        });
        if ((startup is DesktopManagedFilterConfiguration.RuleIncluded or DesktopManagedFilterConfiguration.NotRequested) &&
            saved != (startup == DesktopManagedFilterConfiguration.RuleIncluded))
            details += " " + FoxUi.T("تغییر ذخیره‌شده در اتصال سازگار بعدی اعمال می‌شود.",
                "The saved change applies on the next compatible connection.");
        return details;
    }

    private void UpdateBasicRouteCheck(bool canToggle, string reason)
    {
        var caption = FoxUi.T("سنجش خودکار پینگ و لوکیشن پس از اتصال", "Automatically check ping and location after connecting");
        var details = FoxUi.T(
            "در اتصال سازگار بعدی، پینگ و موقعیت خروجی یک‌بار سنجیده می‌شوند؛ ذخیرهٔ این گزینه اتصال را از نو برقرار نمی‌کند.",
            "Measures ping and exit location once on the next compatible connection; saving does not reconnect.");
        _basicCheck.IsEnabled = canToggle;
        _basicCheckCaption.Text = caption;
        _basicCheckDetails.Text = details + " " + reason;
        Avalonia.Automation.AutomationProperties.SetName(_basicCheck, caption);
        Avalonia.Automation.AutomationProperties.SetHelpText(_basicCheck, _basicCheckDetails.Text);
    }

    private void UpdateRouteHistory()
    {
        _routeHistoryTitle.Text = FoxUi.T("نتیجهٔ بررسی‌های اخیر مسیر", "Recent route checks");
        _routeHistoryDescription.Text = FoxUi.T(
            "تا ۶ بررسی خودکار اخیر، از تازه‌ترین. این زمان فقط برای مقصد تست تنظیم‌شده است، نه سرعت سایت‌ها. اینجا تست جدیدی اجرا نمی‌شود و تاریخچه با بستن برنامه پاک می‌شود.",
            "Up to six automatic checks, newest first. Times are for the configured check destination, not website speed. This view runs no new checks. History clears when the app closes.");
        _clearRouteHistory.Content = FoxUi.T("پاک‌کردن تاریخچه", "Clear check history");
        _routeHistory.Children.Clear();
        var rows = _modules.ReadRecentRouteChecks();
        _clearRouteHistory.IsEnabled = rows.Count != 0;
        if (rows.Count == 0)
        {
            _routeHistory.Children.Add(Text("هنوز نتیجه‌ای از بررسی مسیر ثبت نشده است.", "No route check results yet.", 12));
            return;
        }
        foreach (var row in rows)
        {
            var label = row switch
            {
                { Outcome: DesktopRouteCheckOutcome.Responded, ResponseTimeMs: int ms } =>
                    Text($"زمان پاسخ مقصد تست تنظیم‌شده: {ms} میلی‌ثانیه", $"Configured check response time: {ms} ms", 12),
                { Outcome: DesktopRouteCheckOutcome.Failed } =>
                    Text("بررسی کامل نشد.", "The check did not complete.", 12),
                _ => Text("بررسی نتیجه‌ای نداشت.", "The check returned no result.", 12),
            };
            _routeHistory.Children.Add(label);
        }
    }

    private void SyncControls()
    {
        var choices = _config.GuiItem.ReadModulePreferences().Values;
        _adBlock.IsChecked = choices.Advertising;
        _trackers.IsChecked = choices.Tracking;
        _udp443.IsChecked = choices.Udp443;
        _routeCheck.IsChecked = _basicCheck.IsChecked = choices.RouteCheck;
        _threatProtection.IsChecked = _config.GuiItem.BlockThreatDomains;
        _ipv6Guard.IsChecked = _config.GuiItem.ProtectIpv6Leak;
        _iranRouting.IsChecked = _config.GuiItem.EnableIranSmartRouting;
        _lanAccess.IsChecked = _config.GuiItem.AllowLocalNetworkAccess;
        _systemProxy.IsChecked = _config.TunModeItem.UseSystemProxyMode;
    }

    private async Task Change(DesktopConnectionModule module, bool enabled, Action refreshView)
    {
        var expected = _config.GuiItem.ReadModulePreferences();
        if (_syncing || expected.Values.Get(module) == enabled) return;
        var clickedRoute = _qualifiedRoute;
        _syncing = true;
        try
        {
            refreshView();
            await RefreshCapability();
            if (!enabled || (IsCurrentRoute(clickedRoute) &&
                DesktopModuleCapability.AllowsPreference(CurrentCapability.Evaluate(module))))
            {
                var capability = CurrentCapability;
                var proposed = _modules.ApplyChoice(expected.Values, module, enabled);
                bool SameSelection() => IsCurrentRoute(clickedRoute);
                async Task<bool> IsStillQualified() => SameSelection() &&
                    await ReadCapability(clickedRoute).ConfigureAwait(false) == capability && SameSelection();
                var commit = await ConfigHandler.CommitDesktopModulePreferences(_config, expected, proposed,
                    capability, !enabled ? null : SameSelection, confirmBeforeCommit: !enabled ? null : IsStillQualified);
                _error.IsVisible = commit is null;
                if (commit is not null)
                {
                    _undo = (commit, expected.Values);
                    if (CoreManager.Instance.IsRunning && module != DesktopConnectionModule.RouteCheck)
                        StatusBarViewModel.Instance.ReloadRequested.Publish();
                }
            }
        }
        finally
        {
            SyncControls();
            _syncing = false;
            refreshView();
        }
    }

    private static string CapabilityReason(DesktopModuleCompatibility compatibility) => compatibility switch
    {
        DesktopModuleCompatibility.NextConnection => FoxUi.T(
            "برای اتصال سازگار بعدی قابل تنظیم است؛ اکنون مسیر آماده‌ای برای سنجش تأیید نشده.",
            "Available for the next compatible connection; no ready route for measurement is confirmed now."),
        DesktopModuleCompatibility.NoSelection => FoxUi.T("ابتدا یک پروفایل انتخاب کنید.", "Select a profile first."),
        DesktopModuleCompatibility.ImportedJson => FoxUi.T("JSON یا قالب سفارشی تغییر نمی‌کند.", "Imported JSON or a custom template is not modified."),
        DesktopModuleCompatibility.ComplexRoute => FoxUi.T("زنجیرهٔ پراکسی یا گروه مسیر تأیید نشده است.", "Proxy chains and route groups are not qualified."),
        DesktopModuleCompatibility.OtherCore => FoxUi.T("فقط مسیرهای داخلی Xray و sing-box پشتیبانی می‌شوند.", "Only app-generated Xray and sing-box routes are supported."),
        DesktopModuleCompatibility.AlreadyEnforced => FoxUi.T("TUN سازگار از قبل UDP/443 را مسدود می‌کند؛ این گزینه در TUN تغییری ایجاد نمی‌کند.",
            "The managed TUN route already blocks UDP/443; this preference does not change it."),
        DesktopModuleCompatibility.PermissionRequired => FoxUi.T("برای TUN ویندوز دسترسی مدیر لازم است.", "Windows TUN requires Administrator permission."),
        DesktopModuleCompatibility.UnknownContext => FoxUi.T("سازگاری مسیر مشخص نیست. دوباره بررسی کنید.", "Selected-route compatibility is unknown. Refresh to try again."),
        _ => FoxUi.T("مسیر انتخابی برای اتصال بعدی سازگار است.", "Selected route is compatible for the next connection."),
    };

    private static string FormatSmartRow(DesktopSmartEngineProposalRow row)
    {
        var name = row.Module switch
        {
            DesktopConnectionModule.Advertising => FoxUi.T("دامنه‌های تبلیغاتی", "Advertising domains"),
            DesktopConnectionModule.Tracking => FoxUi.T("ردیاب‌های منتخب", "Selected trackers"),
            DesktopConnectionModule.RouteCheck => FoxUi.T("بررسی اختیاری مسیر", "Optional route check"),
            _ => "UDP/443",
        };
        var saved = FoxUi.T("ذخیره‌شده", "Saved") + ": " + OnOff(row.Saved);
        var change = row switch
        {
            { EligibleChange: bool enabled, Timing: DesktopSmartEngineTiming.NextGeneratedConnection } =>
                FoxUi.T("پیشنهاد", "Suggested") + ": " + OnOff(enabled) + " · " +
                FoxUi.T("در اتصال داخلی بعدی", "Next app-generated connection"),
            { EligibleChange: bool enabled, Timing: DesktopSmartEngineTiming.NextRouteReady } =>
                FoxUi.T("پیشنهاد", "Suggested") + ": " + OnOff(enabled) + " · " +
                FoxUi.T("در بررسی اختیاری اتصال بعدی", "Next connection’s optional route check"),
            { Requested: bool requested } when !DesktopModuleCapability.AllowsPreference(row.Compatibility) =>
                FoxUi.T("پیشنهاد در دسترس نیست", "Suggestion unavailable") + " (" + OnOff(requested) + ") · " +
                CapabilityReason(row.Compatibility),
            { Requested: not null } => FoxUi.T("از قبل مطابق پیشنهاد است", "Already matches suggestion"),
            _ => FoxUi.T("بدون تغییر", "Keep current preference"),
        };
        return $"{name} · {saved} · {change}";

        static string OnOff(bool value) => value ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off");
    }

    private static string SearchKey(string? text) =>
        (text ?? "").Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("\u200c", "", StringComparison.Ordinal);

    private static TextBlock CategoryHeading(string fa, string en) =>
        new() { Text = FoxUi.T(fa, en), FontSize = 15, FontWeight = FontWeight.SemiBold, Opacity = 0.85, Margin = new Thickness(2, 6, 2, 0), TextWrapping = TextWrapping.Wrap };

    private static TextBlock Text(string fa, string en, double size = 13) =>
        new() { Text = FoxUi.T(fa, en), FontSize = size, TextWrapping = TextWrapping.Wrap };

    private static Border Card(string icon, string fa, string en, string faDescription, string enDescription, Control? accessory = null)
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), ColumnSpacing = 8 };
        var title = Text(fa, en, 14.5);
        title.FontWeight = FontWeight.SemiBold;
        Grid.SetColumn(title, 1);
        heading.Children.Add(new TextBlock { Text = icon, FontSize = 15, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        heading.Children.Add(title);
        var subtitle = Text(faDescription, enDescription, 12.5);
        subtitle.Opacity = 0.78;
        var body = new StackPanel { Spacing = 4, Children = { heading, subtitle } };
        if (accessory is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(accessory, title.Text);
            body.Children.Add(accessory);
        }
        return new Border { Classes = { "DicodeCard" }, Padding = new Thickness(11), Child = body };
    }
}
