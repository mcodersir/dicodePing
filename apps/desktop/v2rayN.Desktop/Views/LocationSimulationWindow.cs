using Avalonia.Layout;
using NativeWebView.Core;
using ServiceLib.Common;
using System.Text.Json;

namespace v2rayN.Desktop.Views;

/// <summary>An offline test page. This is intentionally not an OS location provider.</summary>
public sealed class LocationSimulationWindow : Window
{
    private readonly CancellationTokenSource _closing = new();
    private NativeWebView.Controls.NativeWebView? _web;
    private bool _closed;
    private string? _allowedPage;

    public LocationSimulationWindow()
    {
        Title = FoxUi.T("آزمایش موقعیت GPS", "GPS location lab");
        var persian = FoxUi.T("fa", "en") == "fa";
        Width = 620;
        Height = 620;
        MinWidth = 315;
        MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var latitude = Input("عرض جغرافیایی", "Latitude", "35.6892");
        var longitude = Input("طول جغرافیایی", "Longitude", "51.3890");
        var accuracy = Input("دقت (متر)", "Accuracy (metres)", "20");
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
        presetApply.Click += (_, _) =>
        {
            var index = presetList.SelectedIndex;
            if (index < 0 || index >= matches.Count) return;
            var preset = matches[index];
            latitude.Text = preset.Latitude;
            longitude.Text = preset.Longitude;
            presetPicker.IsVisible = false;
            presetToggle.Focus();
        };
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
        var place = new Button { IsEnabled = false, Content = FoxUi.T("آزمایش موقعیت", "Test location") };
        var clear = new Button { IsEnabled = false, Content = FoxUi.T("پاک‌کردن", "Clear") };
        var close = new Button { Content = FoxUi.T("بستن", "Close") };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = FoxUi.T("در حال آماده‌سازی مرورگر آزمایش…", "Preparing the test browser…") };
        var host = new Border { MinHeight = 210, CornerRadius = new CornerRadius(14), ClipToBounds = true };
        var controls = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = FoxUi.T("موقعیت آزمایشی فقط در صفحهٔ داخلی همین پنجره اعمال می‌شود؛ موقعیت سیستم، سایت‌های دیگر و IP تغییر نمی‌کنند.",
                        "The simulated location applies only to the built-in page in this window. It does not change system location, other sites or your IP address."),
                    TextWrapping = TextWrapping.Wrap,
                },
                presetToggle, presetPicker, latitude, longitude, accuracy,
                new WrapPanel { Children = { place, clear, close } },
                state, host,
            },
        };
        Content = new ScrollViewer { Content = controls, Padding = new Thickness(18) };
        close.Click += (_, _) => Close();
        place.Click += (_, _) =>
        {
            if (_web is null || _closed) return;
            if (!LocationSimulationPage.TryPoint(latitude.Text, longitude.Text, accuracy.Text, out var point))
            {
                state.Text = FoxUi.T("عرض: ۹۰- تا ۹۰، طول: ۱۸۰- تا ۱۸۰، دقت: ۰ تا ۱۰۰٬۰۰۰ متر.",
                    "Enter latitude −90 to 90, longitude −180 to 180 and accuracy 0 to 100,000 metres.");
                return;
            }
            ShowPoint(point);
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
        Opened += async (_, _) =>
        {
            try
            {
                if (OperatingSystem.IsWindows()) NativeWebView.Platform.Windows.NativeWebViewPlatformWindowsModule.RegisterDefault();
                else if (OperatingSystem.IsMacOS()) NativeWebView.Platform.macOS.NativeWebViewPlatformMacOSModule.RegisterDefault();
                else if (OperatingSystem.IsLinux()) NativeWebView.Platform.Linux.NativeWebViewPlatformLinuxModule.RegisterDefault();
                else throw new PlatformNotSupportedException();

                var web = new NativeWebView.Controls.NativeWebView { IsDevToolsEnabled = false, IsContextMenuEnabled = false };
                _web = web;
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
                ShowPoint(null);
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (_closed) return;
                host.Child = null;
                _web?.Dispose();
                _web = null;
                state.Text = FoxUi.T("مرورگر داخلی آماده نشد. WebView2 در ویندوز یا WebKitGTK 4.1 در لینوکس را بررسی کنید.",
                    "The embedded browser did not start. Check WebView2 on Windows or WebKitGTK 4.1 on Linux.");
            }
        };

        TextBox Input(string fa, string en, string value)
        {
            var label = FoxUi.T(fa, en);
            var box = new TextBox { Text = value, PlaceholderText = label, FlowDirection = FlowDirection.LeftToRight };
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            return box;
        }

        void ShowPoint(LocationSimulationPage.Point? point)
        {
            if (_closed || _web is null) return;
            try
            {
                _allowedPage = LocationSimulationPage.UriFor(point, persian);
                _web.Navigate(_allowedPage);
            }
            catch (Exception)
            {
                state.Text = FoxUi.T("صفحهٔ آزمایش باز نشد. دوباره تلاش کنید.", "The test page did not load. Try again.");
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
        if (!TryNumber(lat, -90, 90, out var y)
            || !TryNumber(lon, -180, 180, out var x)
            || !TryNumber(accuracy, 0, 100000, out var a))
            return false;
        point = new Point(y, x, a);
        return true;
    }

    private static bool TryNumber(string? raw, double min, double max, out double result)
    {
        var normalized = (raw ?? "").Trim().Replace('٫', '.').Replace('−', '-');
        for (var i = 0; i < 10; i++) normalized = normalized.Replace((char)('۰' + i), (char)('0' + i)).Replace((char)('٠' + i), (char)('0' + i));
        return (double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                || double.TryParse(normalized, NumberStyles.Float, CultureInfo.CurrentCulture, out result))
            && double.IsFinite(result) && result >= min && result <= max;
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
