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
        Name = "modulesAutomaticCheckStatus", TextWrapping = TextWrapping.Wrap, FontSize = 12,
    };
    private readonly TextBlock _routeHistoryTitle = new()
    {
        Name = "modulesRouteHistoryHeading", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold,
    };
    private readonly TextBlock _routeHistoryDescription = new()
    {
        Name = "modulesRouteHistoryDescription", TextWrapping = TextWrapping.Wrap, FontSize = 12,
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
        _extraBadges = Enumerable.Range(0, 4).Select(_ => new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.78 }).ToArray();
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
        var categoryChips = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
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
        var smartSummary = new TextBlock { Name = "modulesSmartSummary", TextWrapping = TextWrapping.Wrap, FontSize = 13 };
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
                "بستن دامنه‌های تبلیغاتی شناخته‌شده.",
                "Blocks selected ad domains."),
            Make(DesktopConnectionModule.Tracking, "◇", "ضدردیابی", "Anti-tracking",
                "بستن ردیاب‌های آماری و تحلیلی.",
                "Blocks selected analytics trackers."),
        };
        var extraPrivacy = new[]
        {
            MakeExtra(0, _threatProtection, "◈", "محافظت تهدیدات", "Threat protection",
                "مسدودسازی دامنه‌های مخرب و ماینینگ.",
                "Blocks known cryptominer and malware domains.",
                () => _config.GuiItem.BlockThreatDomains, value => _config.GuiItem.BlockThreatDomains = value),
            MakeExtra(1, _ipv6Guard, "⛨", "محافظت نشت IPv6", "IPv6 leak guard",
                "بستن ترافیک خروجی IPv6 برای جلوگیری از نشت.",
                "Blocks IPv6 ::/0 egress on managed routes.",
                () => _config.GuiItem.ProtectIpv6Leak, value => _config.GuiItem.ProtectIpv6Leak = value),
        };
        var route = new[]
        {
            Make(DesktopConnectionModule.RouteCheck, "◎", "پینگ و لوکیشن خودکار", "Auto ping & location",
                "دریافت پینگ و کشور خروجی پس از اتصال.",
                "Checks ping and exit location right after connecting."),
            Make(DesktopConnectionModule.Udp443, "⇥", "مسدودسازی UDP/443", "Block UDP 443",
                "غیرفعال‌سازی QUIC برای پایداری بهتر.",
                "Disables QUIC UDP/443 on proxy routes."),
        };
        var extraRoute = new[]
        {
            MakeExtra(2, _iranRouting, "⊕", "مسیریابی هوشمند ایران", "Iran smart routing",
                "عبور مستقیم دامنه‌های ‎.ir‎ بدون قطع VPN.",
                "Routes .ir domains directly.",
                () => _config.GuiItem.EnableIranSmartRouting, value => _config.GuiItem.EnableIranSmartRouting = value),
            MakeExtra(3, _lanAccess, "⊞", "شبکه محلی (LAN)", "Local network (LAN)",
                "دسترسی مستقیم به روتر و شبکه داخلی.",
                "Keeps private LAN direct.",
                () => _config.GuiItem.AllowLocalNetworkAccess, value => _config.GuiItem.AllowLocalNetworkAccess = value),
        };
        var systemProxyBadge = new TextBlock { Name = "modulesSystemProxyBadge", TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.78 };
        var systemProxyCard = Card("⇄", "پروکسی سیستم (به‌جای TUN)", "System proxy (without TUN)",
            "خاموش‌کردن TUN و استفاده از پروکسی سیستم بدون دسترسی ادمین.",
            "Turns off TUN and uses OS proxy without root/admin.",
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
            "حالت‌های MASQUE H3/H2، اسکن، پنهان‌کاری و زنجیرهٔ سایفون CDN.",
            "MASQUE H3/H2, scan, obfuscation & Psiphon CDN fronting.",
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
            "پینگ و لوکیشن سرور متصل فعلی را الان آزمایش می‌کند.",
            "Tests current connected server ping and location on demand.", quickCheckButton);
        var lab = Card("⌖", "آزمایشگاه موقعیت GPS", "GPS location lab",
            "تست مختصات دلخواه در صفحهٔ آزمایش داخلی.",
            "Test custom coordinates in the local fixture.", locationLab);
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
                button.Opacity = selected ? 1.0 : 0.72;
                button.BorderThickness = new Thickness(selected ? 1.5 : 1);
            }
        }
        foreach (var (key, fa, en) in chipDefinitions)
        {
            var chip = new Button
            {
                Name = $"modulesCat_{key}",
                Content = FoxUi.T(fa, en),
                Margin = new Thickness(0, 0, 6, 4),
                Padding = new Thickness(10, 5),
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
            routeHeading.IsVisible = systemProxyCard.IsVisible || warpEntryCard.IsVisible || route.Any(item => item.Card.IsVisible) || extraRoute.Any(item => item.Card.IsVisible);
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
            lab.IsVisible = InCat("tools") && filters.SelectedIndex == 0 &&
                (query.Length == 0 || "آزمایشگاه موقعیت GPS Location lab".Contains(query, StringComparison.OrdinalIgnoreCase));
            primaryLifecycle.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("وضعیت محلی هسته عیب یابی core health local lifecycle troubleshoot").Contains(query, StringComparison.OrdinalIgnoreCase));
            report.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("گزارش اتصال عیب یابی connection diagnostics report").Contains(query, StringComparison.OrdinalIgnoreCase));
            structure.IsVisible = InCat("tools") && filters.SelectedIndex != 2 &&
                (query.Length == 0 || SearchKey("بررسی ساختار کانفیگ JSON configuration structure check").Contains(query, StringComparison.OrdinalIgnoreCase));
            toolsHeading.IsVisible = quickCheckCard.IsVisible || lab.IsVisible || primaryLifecycle.IsVisible || report.IsVisible || structure.IsVisible;
            empty.IsVisible = !privacyHeading.IsVisible && !routeHeading.IsVisible && !coreUpdatesHeading.IsVisible && !smartHeading.IsVisible && !toolsHeading.IsVisible;
        }

        (Border Card, string Search, Func<bool> Read) MakeExtra(int badgeIndex, ToggleSwitch toggle, string icon,
            string fa, string en, string faInfo, string enInfo, Func<bool> getter, Action<bool> setter)
        {
            var badge = _extraBadges[badgeIndex];
            var card = Card(icon, fa, en, faInfo, enInfo, toggle);
            ((StackPanel)card.Child!).Children.Add(badge);
            toggle.IsCheckedChanged += async (_, _) =>
            {
                if (_syncing) return;
                var next = toggle.IsChecked == true;
                if (getter() == next) return;
                if (next && CurrentCapability.Evaluate(DesktopConnectionModule.Advertising) != DesktopModuleCompatibility.Supported)
                {
                    _syncing = true;
                    toggle.IsChecked = false;
                    _syncing = false;
                    return;
                }
                setter(next);
                await ConfigHandler.SaveConfig(_config);
                refreshUi?.Invoke();
            };
            return (card, SearchKey($"{fa} {en} {faInfo} {enInfo}"), getter);
        }

        (DesktopConnectionModule Id, Border Card, string Search) Make(DesktopConnectionModule id, string icon,
            string fa, string en, string faInfo, string enInfo)
        {
            var badge = new TextBlock { Name = $"modulesStatus{id}", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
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
        for (var i = 0; i < _extraToggles.Length; i++)
        {
            var saved = extraStates[i];
            _extraToggles[i].IsEnabled = !_syncing && (saved || extraCompat == DesktopModuleCompatibility.Supported);
            _extraBadges[i].Text = (saved ? FoxUi.T("روشن", "On") : FoxUi.T("خاموش", "Off")) + " · " + extraReason;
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
                if (commit is not null) _undo = (commit, expected.Values);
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
