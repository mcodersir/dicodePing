using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildCoreSelectionCard()
    {
        var inspect = new Button
        {
            Name = "modulesInspectSmartCore",
            Content = FoxUi.T("دیدن هستهٔ انتخاب‌شده", "Show selected core"),
            IsEnabled = _modules.CanInspectCoreSelection,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var status = new TextBlock
        {
            Name = "modulesSmartCoreStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false,
        };
        var card = Card("◇", "انتخاب هوشمند هسته", "Smart core selection",
            "دلیل انتخاب هسته برای پروفایل عادی را نشان می‌دهد. اتصال، سرعت و پینگ را آزمایش نمی‌کند و تنظیمی را تغییر نمی‌دهد.",
            "Explains the expected core for an ordinary profile. It does not test connection, speed or latency or change settings.", inspect);
        Avalonia.Automation.AutomationProperties.SetName(inspect, inspect.Content?.ToString());
        ((StackPanel)card.Child!).Children.Add(status);
        long request = 0;
        DetachedFromVisualTree += (_, _) =>
        {
            request++;
            status.Text = null;
            status.IsVisible = false;
            inspect.IsEnabled = _modules.CanInspectCoreSelection;
        };
        inspect.Click += async (_, _) =>
        {
            if (!inspect.IsEnabled || TopLevel.GetTopLevel(this) is not { } owner) return;
            var generation = ++request;
            var checkedRoute = SelectedRoute;
            inspect.IsEnabled = false;
            status.Text = null;
            status.IsVisible = false;
            DesktopCoreSelection? candidate;
            try
            {
                // AppManager queries the profile store for every explicit inspection. The Modules
                // capability cache cannot see same-ID edits to the selected profile.
                var fresh = await ReadCapability(checkedRoute);
                if (generation != request || !ReferenceEquals(TopLevel.GetTopLevel(this), owner) ||
                    !IsCurrentRoute(checkedRoute) || !inspect.IsEffectivelyVisible)
                    return;
                candidate = _modules.InspectCoreSelection(fresh);
            }
            finally
            {
                if (generation == request) inspect.IsEnabled = _modules.CanInspectCoreSelection;
            }

            status.IsVisible = true;
            if (candidate is not { } choice)
            {
                status.Text = FoxUi.T(
                    "برای این مسیر انتخاب هسته گزارش نشده است. ابتدا یک پروفایل عادی سازگار را انتخاب و دوباره بررسی کنید. JSON واردشده، زنجیره‌ها و TUN خارج از محدودهٔ این گزارش‌اند.",
                    "No core decision is available for this route. Select a compatible ordinary profile and inspect again. Imported JSON, chains and TUN are outside this report.");
                return;
            }
            var name = choice.Core == ECoreType.Xray ? "Xray" : "sing-box";
            var reason = choice.Reason switch
            {
                DesktopCoreSelectionReason.ProfileChoice =>
                    FoxUi.T("انتخاب صریح همین پروفایل حفظ شده است.", "The explicit core selected on this profile is respected."),
                DesktopCoreSelectionReason.ConfiguredDefault =>
                    FoxUi.T("از پیش‌فرضی که در تنظیمات برنامه انتخاب کرده‌اید استفاده می‌شود.", "Uses the default selected in the app settings."),
                DesktopCoreSelectionReason.VlessCompatibility =>
                    FoxUi.T("این پروفایل VLESS گزینهٔ حمل‌ونقل یا سوکت ویژهٔ Xray دارد و هسته‌ای به‌صراحت برای آن انتخاب نشده است.",
                        "This VLESS profile uses an Xray-specific transport or socket option and does not have an explicit core."),
                _ => FoxUi.T("پیش‌فرض داخلی برنامه استفاده می‌شود.", "Uses the app's built-in default."),
            };
            status.Text = FoxUi.T($"هستهٔ مورد انتظار در زمان بررسی: {name}. {reason}", $"Expected core at check: {name}. {reason}");
        };
        return card;
    }
}
