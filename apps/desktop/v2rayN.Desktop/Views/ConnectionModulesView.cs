using ServiceLib.Services;

namespace v2rayN.Desktop.Views;

internal sealed class ConnectionModulesView : UserControl
{
    private readonly Config _config;
    private readonly CheckBox _basicCheck;
    private readonly ToggleSwitch _adBlock = new() { Name = "modulesAdBlock" };
    private readonly ToggleSwitch _routeCheck = new() { Name = "modulesRouteCheck" };
    private readonly ToggleSwitch _trackers = new() { Name = "modulesTrackerBlock" };
    private readonly ToggleSwitch _udp443 = new() { Name = "modulesUdp443" };
    private readonly TextBlock _error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<DesktopConnectionModule, TextBlock> _badges = [];
    private readonly Dictionary<DesktopConnectionModule, ToggleSwitch> _switches;
    private readonly TextBlock _active = new() { TextWrapping = TextWrapping.Wrap };
    private DesktopModuleCapability _capability = new(null, null, false, false, Unknown: true);
    private bool _syncing;

    public ConnectionModulesView(Config config, CheckBox basicCheck)
    {
        _config = config;
        _basicCheck = basicCheck;
        _switches = new()
        {
            [DesktopConnectionModule.Advertising] = _adBlock, [DesktopConnectionModule.Tracking] = _trackers,
            [DesktopConnectionModule.RouteCheck] = _routeCheck, [DesktopConnectionModule.Udp443] = _udp443,
        };
        var title = Text("ماژول‌ها", "Modules", 22);
        title.FontWeight = FontWeight.SemiBold;
        var locationLab = new Button
        {
            Name = "modulesLocationLab",
            Content = FoxUi.T("باز کردن ابزار آزمایش", "Open location lab"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        locationLab.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window owner)
                await new LocationSimulationWindow().ShowDialog(owner);
        };
        var search = new TextBox { Name = "modulesSearch", PlaceholderText = FoxUi.T("جست‌وجوی ماژول‌ها", "Search modules"), MaxLength = 100 };
        var filters = new ComboBox { Name = "modulesFilter", MinHeight = 40 };
        filters.ItemsSource = new[] { FoxUi.T("همه", "All"), FoxUi.T("سازگار با مسیر انتخابی", "Compatible with selected route"), FoxUi.T("انتخاب‌شده", "Selected preferences") };
        filters.SelectedIndex = 0;
        var refresh = new Button { Name = "modulesRefresh", Content = FoxUi.T("بررسی سازگاری مسیر انتخابی", "Refresh selected-route compatibility") };
        Avalonia.Automation.AutomationProperties.SetName(search, search.PlaceholderText);
        Avalonia.Automation.AutomationProperties.SetName(filters, FoxUi.T("فیلتر ماژول‌ها", "Filter modules"));
        var privacyHeading = Text("حریم خصوصی", "Privacy", 17);
        var routeHeading = Text("اتصال", "Connection", 17);
        var labHeading = Text("ابزار آزمایشی", "Experimental tool", 17);
        var empty = Text("ماژولی با این فیلتر پیدا نشد.", "No modules match these filters.");
        var privacy = new[]
        {
            Make(DesktopConnectionModule.Advertising, "⊘", "مسدودسازی دامنه‌های تبلیغاتی", "Block advertising domains",
                "چند دامنهٔ منتخب تبلیغاتی را می‌بندد. تبلیغات داخل ویدیو را تضمینی حذف نمی‌کند.",
                "Blocks selected ad domains. This does not guarantee in-video ad removal."),
            Make(DesktopConnectionModule.Tracking, "◇", "مسدودسازی ردیاب‌های منتخب", "Block selected trackers",
                "فقط چند دامنهٔ تحلیلی منتخب مسدود می‌شوند.",
                "Only selected analytics domains are blocked."),
        };
        var route = new[]
        {
            Make(DesktopConnectionModule.RouteCheck, "◎", "بررسی خودکار مسیر", "Automatic route check",
                "پس از اتصال تأخیر مسیر را اندازه می‌گیرد. با خاموش کردن آن، بررسی ضروری آغاز اتصال همچنان انجام می‌شود.",
                "Measures route delay after connecting. Disabling this does not remove the startup health check."),
            Make(DesktopConnectionModule.Udp443, "⇥", "مسدودسازی UDP روی پورت ۴۴۳", "Block UDP 443",
                "برای عیب‌یابی HTTP/3؛ ممکن است روی برنامه‌های وابسته به این پورت اثر بگذارد.",
                "Troubleshoot HTTP/3. Apps that rely on this port may be affected."),
        };
        var lab = Card("⌖", "آزمایش موقعیت GPS", "GPS location lab",
            "مختصات دلخواه را در صفحهٔ آزمایش داخلی امتحان کنید. این ابزار GPS سیستم، مرورگر اصلی یا IP را تغییر نمی‌دهد.",
            "Test custom coordinates in a local browser fixture. This does not change system GPS, your main browser, or your IP.", locationLab);
        var stack = new StackPanel { MaxWidth = 720, Spacing = 10, Margin = new Thickness(4, 6, 8, 12),
            Children = { title, _active, search, filters, refresh, privacyHeading } };
        foreach (var card in privacy) stack.Children.Add(card.Card);
        stack.Children.Add(routeHeading);
        foreach (var card in route) stack.Children.Add(card.Card);
        stack.Children.Add(labHeading); stack.Children.Add(lab); stack.Children.Add(empty); stack.Children.Add(_error);
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = stack,
        };

        _error.Text = FoxUi.T("ذخیرهٔ تنظیمات انجام نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
        void Filter()
        {
            var query = SearchKey(search.Text);
            foreach (var item in privacy.Concat(route))
                item.Card.IsVisible =
                    (query.Length == 0 || item.Search.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
                    (filters.SelectedIndex switch
                    {
                        1 => _capability.Evaluate(item.Id) is DesktopModuleCompatibility.Supported or DesktopModuleCompatibility.AlreadyEnforced,
                        2 => Read(item.Id),
                        _ => true,
                    });
            privacyHeading.IsVisible = privacy.Any(item => item.Card.IsVisible);
            routeHeading.IsVisible = route.Any(item => item.Card.IsVisible);
            labHeading.IsVisible = lab.IsVisible = filters.SelectedIndex == 0 &&
                (query.Length == 0 || "آزمایش موقعیت GPS Location lab".Contains(query, StringComparison.OrdinalIgnoreCase));
            empty.IsVisible = !privacyHeading.IsVisible && !routeHeading.IsVisible && !labHeading.IsVisible;
        }

        (DesktopConnectionModule Id, Border Card, string Search) Make(DesktopConnectionModule id, string icon,
            string fa, string en, string faInfo, string enInfo)
        {
            var badge = new TextBlock { Name = $"modulesStatus{id}", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            _badges[id] = badge;
            var card = Card(icon, fa, en, faInfo, enInfo, _switches[id]);
            ((StackPanel)card.Child!).Children.Add(badge);
            return (id, card, SearchKey($"{fa} {en} {faInfo} {enInfo}"));
        }

        void UpdateAndFilter() { UpdateStatus(); Filter(); }
        search.TextChanged += (_, _) => Filter();
        filters.SelectionChanged += (_, _) => Filter();
        refresh.Click += async (_, _) => { await RefreshCapability(); UpdateAndFilter(); };
        AttachedToVisualTree += async (_, _) => { await RefreshCapability(); UpdateAndFilter(); };
        foreach (var (module, control) in _switches)
            control.IsCheckedChanged += async (_, _) => await Change(module, control.IsChecked == true, UpdateAndFilter);
        _basicCheck.IsCheckedChanged += async (_, _) => await Change(DesktopConnectionModule.RouteCheck, _basicCheck.IsChecked == true, UpdateAndFilter);
        _syncing = true;
        SyncControls();
        _syncing = false;
        UpdateAndFilter();
    }

    private async Task RefreshCapability()
    {
        var selected = _config.IndexId;
        var tun = _config.TunModeItem?.EnableTun == true;
        try
        {
            var app = AppManager.Instance;
            var item = await app.GetProfileItem(selected);
            var core = item is null ? default(ECoreType?) : app.GetCoreType(item, item.ConfigType);
            var template = core is ECoreType.Xray or ECoreType.sing_box ? await app.GetFullConfigTemplateItem(core.Value) : null;
            if (_config.IndexId != selected || (_config.TunModeItem?.EnableTun == true) != tun)
                _capability = new(null, null, tun, false, true);
            else
                _capability = new(item?.ConfigType, core, tun,
                    template is { Enabled: true } && !string.IsNullOrWhiteSpace(tun ? template.TunConfig : template.Config));
        }
        catch (Exception)
        {
            // A missing/inaccessible profile store is not a supported path.
            _capability = new(null, null, tun, false, true);
        }
    }

    private bool Read(DesktopConnectionModule module) => module switch
    {
        DesktopConnectionModule.Advertising => _config.GuiItem.BlockManagedAdvertisingDomains,
        DesktopConnectionModule.Tracking => _config.GuiItem.BlockManagedTrackingDomains,
        DesktopConnectionModule.RouteCheck => _config.GuiItem.AutoCheckConnectedRoute,
        _ => _config.GuiItem.BlockManagedUdp443,
    };

    private void Write(DesktopConnectionModule module, bool enabled)
    {
        switch (module)
        {
            case DesktopConnectionModule.Advertising: _config.GuiItem.BlockManagedAdvertisingDomains = enabled; break;
            case DesktopConnectionModule.Tracking: _config.GuiItem.BlockManagedTrackingDomains = enabled; break;
            case DesktopConnectionModule.RouteCheck: _config.GuiItem.AutoCheckConnectedRoute = enabled; break;
            case DesktopConnectionModule.Udp443: _config.GuiItem.BlockManagedUdp443 = enabled; break;
        }
    }

    private void UpdateStatus()
    {
        _active.Text = CoreManager.Instance.IsRunning
            ? FoxUi.T("در آخرین بررسی اتصال فعال بود. اثر ماژول‌ها روی آن تأیید نشده؛ ذخیره اتصال را قطع نمی‌کند.",
                "At last check the current connection was running. Effective module rules have not been verified; saving does not restart it.")
            : FoxUi.T("اتصال فعال نیست. تنظیم‌ها مربوط به اتصال سازگار بعدی‌اند.",
                "No active connection. Preferences apply to the next compatible connection.");
        foreach (var (module, badge) in _badges)
        {
            var compatibility = _capability.Evaluate(module);
            var reason = compatibility switch
            {
                DesktopModuleCompatibility.NoSelection => FoxUi.T("ابتدا یک پروفایل انتخاب کنید.", "Select a profile first."),
                DesktopModuleCompatibility.ImportedJson => FoxUi.T("JSON یا قالب سفارشی تغییر نمی‌کند.", "Imported JSON or a custom template is not modified."),
                DesktopModuleCompatibility.ComplexRoute => FoxUi.T("زنجیرهٔ پراکسی یا گروه مسیر تأیید نشده است.", "Proxy chains and route groups are not qualified."),
                DesktopModuleCompatibility.OtherCore => FoxUi.T("فقط مسیرهای داخلی Xray و sing-box پشتیبانی می‌شوند.", "Only app-generated Xray and sing-box routes are supported."),
                DesktopModuleCompatibility.AlreadyEnforced => FoxUi.T("TUN سازگار از قبل UDP/443 را مسدود می‌کند؛ این گزینه در TUN تغییری ایجاد نمی‌کند.",
                    "The managed TUN route already blocks UDP/443; this preference does not change it."),
                DesktopModuleCompatibility.UnknownContext => FoxUi.T("سازگاری مسیر مشخص نیست. دوباره بررسی کنید.", "Selected-route compatibility is unknown. Refresh to try again."),
                _ => FoxUi.T("مسیر انتخابی برای اتصال بعدی سازگار است.", "Selected route is compatible for the next connection."),
            };
            badge.Text = (Read(module) ? FoxUi.T("تنظیم ذخیره‌شده: روشن", "Saved preference: on") :
                FoxUi.T("تنظیم ذخیره‌شده: خاموش", "Saved preference: off")) + " · " + reason;
            _switches[module].IsEnabled = !_syncing && (Read(module) || compatibility == DesktopModuleCompatibility.Supported);
        }
    }

    private void SyncControls()
    {
        _adBlock.IsChecked = _config.GuiItem.BlockManagedAdvertisingDomains;
        _trackers.IsChecked = _config.GuiItem.BlockManagedTrackingDomains;
        _udp443.IsChecked = _config.GuiItem.BlockManagedUdp443;
        _routeCheck.IsChecked = _basicCheck.IsChecked = _config.GuiItem.AutoCheckConnectedRoute;
    }

    private async Task Change(DesktopConnectionModule module, bool enabled, Action refreshView)
    {
        if (_syncing || Read(module) == enabled) return;
        _syncing = true;
        var previous = Read(module);
        try
        {
            refreshView();
            await RefreshCapability();
            if (!enabled || _capability.Evaluate(module) == DesktopModuleCompatibility.Supported)
            {
                Write(module, enabled);
                _error.IsVisible = await ConfigHandler.SaveConfig(_config) != 0;
                if (_error.IsVisible) Write(module, previous);
            }
        }
        finally
        {
            SyncControls();
            _syncing = false;
            refreshView();
        }
    }

    private static string SearchKey(string? text) =>
        (text ?? "").Trim().Replace('ي', 'ی').Replace('ك', 'ک').Replace("\u200c", "", StringComparison.Ordinal);

    private static TextBlock Text(string fa, string en, double size = 14) =>
        new() { Text = FoxUi.T(fa, en), FontSize = size, TextWrapping = TextWrapping.Wrap };

    private static Border Card(string icon, string fa, string en, string faDescription, string enDescription, Control? accessory = null)
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8 };
        var title = Text(fa, en, 16);
        title.FontWeight = FontWeight.SemiBold;
        Grid.SetColumn(title, 1);
        heading.Children.Add(new TextBlock { Text = icon, FontSize = 17 });
        heading.Children.Add(title);
        var body = new StackPanel { Spacing = 6, Children = { heading, Text(faDescription, enDescription) } };
        if (accessory is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(accessory, title.Text);
            body.Children.Add(accessory);
        }
        return new Border { Classes = { "DicodeCard" }, Padding = new Thickness(12), Child = body };
    }
}
