namespace v2rayN.Desktop.Views;

internal sealed class ConnectionModulesView : UserControl
{
    private readonly Config _config;
    private readonly CheckBox _basicCheck;
    private readonly ToggleSwitch _adBlock = new() { Name = "modulesAdBlock" };
    private readonly ToggleSwitch _routeCheck = new() { Name = "modulesRouteCheck" };
    private readonly TextBlock _error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private bool _syncing;

    public ConnectionModulesView(Config config, CheckBox basicCheck)
    {
        _config = config;
        _basicCheck = basicCheck;
        var title = Text("ماژول‌ها", "Modules", 22);
        title.FontWeight = FontWeight.SemiBold;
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
                        "فهرستی محدود از دامنه‌های تبلیغاتی را در اتصال‌های داخلی Xray و sing-box مسدود می‌کند. پس از اتصال مجدد اعمال می‌شود؛ تنظیمات JSON سفارشی و تبلیغات داخل صفحه را تغییر نمی‌دهد.",
                        "Blocks a small list of ad domains in app-generated Xray and sing-box connections. Reconnect to apply. Custom JSON and in-page cosmetic filtering are not affected.", _adBlock),
                    Card("◎", "بررسی خودکار مسیر", "Automatic route check",
                        "بعد از اتصال، تأخیر واقعی و موقعیت مسیر را بررسی می‌کند. خاموش کردن آن بررسی ضروری آغاز اتصال را غیرفعال نمی‌کند.",
                        "Measures real latency and route location after connecting. Turning it off leaves the startup health check enabled.", _routeCheck),
                    Card("⌖", "موقعیت مکانی دستگاه", "Device location",
                        "قابلیت GPS فقط در اندروید در دسترس است.", "The GPS feature is only available on Android."),
                    _error,
                },
            },
        };
        _error.Text = FoxUi.T("ذخیره تنظیمات انجام نشد. دوباره امتحان کنید.", "Settings could not be saved. Try again.");
        SyncControls();
        _adBlock.IsCheckedChanged += async (_, _) => await Change(true, _adBlock.IsChecked == true);
        _routeCheck.IsCheckedChanged += async (_, _) => await Change(false, _routeCheck.IsChecked == true);
        _basicCheck.IsCheckedChanged += async (_, _) => await Change(false, _basicCheck.IsChecked == true);
    }

    private void SyncControls()
    {
        _adBlock.IsChecked = _config.GuiItem.BlockManagedAdvertisingDomains;
        _routeCheck.IsChecked = _basicCheck.IsChecked = _config.GuiItem.AutoCheckConnectedRoute;
    }

    private async Task Change(bool ads, bool enabled)
    {
        if (_syncing) return;
        _syncing = true;
        _adBlock.IsEnabled = _routeCheck.IsEnabled = _basicCheck.IsEnabled = false;
        var previousAds = _config.GuiItem.BlockManagedAdvertisingDomains;
        var previousCheck = _config.GuiItem.AutoCheckConnectedRoute;
        if (ads) _config.GuiItem.BlockManagedAdvertisingDomains = enabled;
        else _config.GuiItem.AutoCheckConnectedRoute = enabled;
        SyncControls();
        try
        {
            _error.IsVisible = await ConfigHandler.SaveConfig(_config) != 0;
            if (_error.IsVisible)
            {
                _config.GuiItem.BlockManagedAdvertisingDomains = previousAds;
                _config.GuiItem.AutoCheckConnectedRoute = previousCheck;
                SyncControls();
            }
        }
        finally
        {
            _adBlock.IsEnabled = _routeCheck.IsEnabled = _basicCheck.IsEnabled = true;
            _syncing = false;
        }
    }

    private static TextBlock Text(string fa, string en, double size = 14) =>
        new() { Text = FoxUi.T(fa, en), FontSize = size, TextWrapping = TextWrapping.Wrap };

    private static Border Card(string icon, string fa, string en, string faDescription, string enDescription, ToggleSwitch? toggle = null)
    {
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*"), ColumnSpacing = 8 };
        var title = Text(fa, en, 16);
        title.FontWeight = FontWeight.SemiBold;
        Grid.SetColumn(title, 1);
        heading.Children.Add(new TextBlock { Text = icon, FontSize = 17 });
        heading.Children.Add(title);
        var body = new StackPanel { Spacing = 6, Children = { heading, Text(faDescription, enDescription) } };
        if (toggle is not null)
        {
            Avalonia.Automation.AutomationProperties.SetName(toggle, title.Text);
            body.Children.Add(toggle);
        }
        return new Border { Classes = { "DicodeCard" }, Padding = new Thickness(12), Child = body };
    }
}
