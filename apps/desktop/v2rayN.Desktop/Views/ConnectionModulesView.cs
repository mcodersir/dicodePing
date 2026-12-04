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
    private bool _syncing;

    public ConnectionModulesView(Config config, CheckBox basicCheck)
    {
        _config = config;
        _basicCheck = basicCheck;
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
        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                MaxWidth = 720, Spacing = 10, Margin = new Thickness(4, 6, 8, 12),
                Children =
                {
                    title,
                    Text("قابلیت‌های اختیاری اتصال را از اینجا تنظیم کنید.", "Configure optional connection features here."),
                    Card("⊘", "مسدودسازی دامنه‌های تبلیغاتی", "Block advertising domains",
                        "دامنه‌های منتخب شبکه‌های تبلیغاتی را در مسیرهای داخلی Xray و sing-box می‌بندد. برای اعمال، دوباره وصل شوید. تبلیغات درون ویدیوی یوتیوب را نمی‌توان با این روش مطمئن حذف کرد؛ دامنه‌های پخش و کانفیگ JSON سفارشی دست‌نخورده می‌مانند.",
                        "Blocks selected ad network domains on app-generated Xray and sing-box routes after reconnecting. Domain filtering does not reliably remove YouTube video ads; video delivery domains and custom JSON are left unchanged.", _adBlock),
                    Card("◎", "بررسی خودکار مسیر", "Automatic route check",
                        "بعد از اتصال، تأخیر واقعی و موقعیت مسیر را بررسی می‌کند. خاموش کردن آن بررسی ضروری آغاز اتصال را غیرفعال نمی‌کند.",
                        "Measures real latency and route location after connecting. Turning it off leaves the startup health check enabled.", _routeCheck),
                    Card("◇", "مسدودسازی ردیاب‌های منتخب", "Block selected trackers",
                        "بعد از اتصال مجدد، چند دامنهٔ شناخته‌شدهٔ تحلیل رفتار را روی مسیرهای مدیریت‌شدهٔ Xray و sing-box مسدود می‌کند؛ همهٔ ردیاب‌ها را پوشش نمی‌دهد و JSON سفارشی دست‌نخورده می‌ماند.",
                        "After reconnect, blocks a small list of third-party analytics domains on managed Xray and sing-box routes. Does not cover every tracker or alter custom JSON.", _trackers),
                    Card("⇥", "مسدودسازی UDP روی پورت ۴۴۳", "Block UDP 443",
                        "برای عیب‌یابی HTTP/3، پس از اتصال مجدد UDP روی پورت ۴۴۳ را در مسیرهای مدیریت‌شده می‌بندد. ممکن است روی برنامه‌های وابسته به این پورت اثر بگذارد؛ JSON سفارشی دست‌نخورده می‌ماند. حالت TUN از قبل این مسدودسازی را دارد.",
                        "Troubleshoot HTTP/3 by blocking UDP on port 443 on managed Xray and sing-box routes after reconnect. May affect apps that require this port; custom JSON is unchanged. TUN already applies this block.", _udp443),
                    Card("⌖", "آزمایش موقعیت GPS", "GPS location lab",
                        "مختصات دلخواه را در صفحهٔ آزمایش داخلی امتحان کنید. این ابزار GPS سیستم، مرورگر اصلی یا IP را تغییر نمی‌دهد.",
                        "Test custom coordinates in a local browser fixture. This does not change system GPS, your main browser, or your IP.", locationLab),
                    _error,
                },
            },
        };
        _error.Text = FoxUi.T("ذخیره تنظیمات انجام نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
        SyncControls();
        _adBlock.IsCheckedChanged += async (_, _) => await Change(_adBlock.IsChecked == true, () => _config.GuiItem.BlockManagedAdvertisingDomains, x => _config.GuiItem.BlockManagedAdvertisingDomains = x);
        _trackers.IsCheckedChanged += async (_, _) => await Change(_trackers.IsChecked == true,
            () => _config.GuiItem.BlockManagedTrackingDomains, x => _config.GuiItem.BlockManagedTrackingDomains = x);
        _udp443.IsCheckedChanged += async (_, _) => await Change(_udp443.IsChecked == true,
            () => _config.GuiItem.BlockManagedUdp443, x => _config.GuiItem.BlockManagedUdp443 = x);
        _routeCheck.IsCheckedChanged += async (_, _) => await ChangeRouteCheck(_routeCheck.IsChecked == true);
        _basicCheck.IsCheckedChanged += async (_, _) => await ChangeRouteCheck(_basicCheck.IsChecked == true);
    }

    private void SyncControls()
    {
        _adBlock.IsChecked = _config.GuiItem.BlockManagedAdvertisingDomains;
        _trackers.IsChecked = _config.GuiItem.BlockManagedTrackingDomains;
        _udp443.IsChecked = _config.GuiItem.BlockManagedUdp443;
        _routeCheck.IsChecked = _basicCheck.IsChecked = _config.GuiItem.AutoCheckConnectedRoute;
    }

    private Task ChangeRouteCheck(bool enabled) =>
        Change(enabled, () => _config.GuiItem.AutoCheckConnectedRoute, x => _config.GuiItem.AutoCheckConnectedRoute = x);

    private async Task Change(bool enabled, Func<bool> read, Action<bool> write)
    {
        if (_syncing || read() == enabled) return;
        _syncing = true;
        SetEnabled(false);
        var previous = read();
        try
        {
            write(enabled);
            SyncControls();
            _error.IsVisible = await ConfigHandler.SaveConfig(_config) != 0;
            if (_error.IsVisible)
            {
                write(previous);
                SyncControls();
            }
        }
        finally
        {
            SetEnabled(true);
            _syncing = false;
        }
    }

    private void SetEnabled(bool enabled) =>
        _adBlock.IsEnabled = _routeCheck.IsEnabled = _basicCheck.IsEnabled = _trackers.IsEnabled = _udp443.IsEnabled = enabled;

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
