using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildTroubleshooterCard()
    {
        var inspect = new Button
        {
            Name = "modulesTroubleshooterInspect",
            Content = FoxUi.T("بررسی وضعیت روی همین دستگاه", "Inspect locally"),
            IsEnabled = _modules.CanInspectTroubleshooting,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var route = new TextBlock { Name = "modulesTroubleshooterRoute", TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var process = new TextBlock { Name = "modulesTroubleshooterProcess", TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var card = Card("◇", "عیب‌یابی محلی اتصال", "Local connection troubleshooter",
            "وضعیت آخر هسته و سازگاری فیلترهای مسیر انتخابی برای اتصال بعدی را جداگانه توضیح می‌دهد. چیزی ارسال نمی‌شود و اتصال تغییر نمی‌کند.",
            "Explains the last core state and the next selected route's filter eligibility separately. Nothing is sent and the connection is not changed.", inspect);
        Avalonia.Automation.AutomationProperties.SetName(inspect, inspect.Content?.ToString());
        var body = (StackPanel)card.Child!;
        body.Children.Add(route);
        body.Children.Add(process);

        inspect.Click += (_, _) =>
        {
            if (!inspect.IsEnabled || _modules.InspectTroubleshooting(CurrentCapability) is not { } found) return;
            var routeDetail = found.SelectedRoute switch
            {
                DesktopNextRouteFinding.NoProfile =>
                    FoxUi.T("ابتدا یک پروفایل انتخاب کنید.", "Select a profile first."),
                DesktopNextRouteFinding.OwnConfiguration =>
                    FoxUi.T("این مسیر از JSON یا قالب سفارشی استفاده می‌کند. فیلترهای برنامه آن را تغییر نمی‌دهند.",
                        "This route uses a custom JSON configuration or template. Built-in filters leave it unchanged."),
                DesktopNextRouteFinding.ManagedElsewhere =>
                    FoxUi.T("این مسیر از جای دیگری مدیریت می‌شود. برای بررسی فیلترهای داخلی، یک پروفایل ساده انتخاب کنید.",
                        "This route is managed elsewhere. Choose an ordinary profile to check built-in filters."),
                DesktopNextRouteFinding.CoreNotQualified =>
                    FoxUi.T("هستهٔ انتخابی برای فیلترهای داخلی تأیید نشده است. در صورت سازگاری پروفایل، Xray یا sing-box را بررسی کنید.",
                        "The selected core is not qualified for built-in filters. Check whether your profile supports Xray or sing-box."),
                DesktopNextRouteFinding.TunPermissionMissing =>
                    FoxUi.T("مجوز لازم برای TUN تأیید نشده است. وضعیت مجوزها را قبل از انتخاب TUN بررسی کنید.",
                        "The permission needed for TUN is not confirmed. Review the app permissions before selecting TUN."),
                DesktopNextRouteFinding.ManagedFiltersEligible =>
                    FoxUi.T("این مسیر برای فیلترهای داخلی در اتصال بعدی سازگار است. اجرای فیلتر روی اتصال فعلی با این ابزار تأیید نمی‌شود.",
                        "Built-in filters are eligible on this next route. This does not confirm that they are applied to the active connection."),
                _ => FoxUi.T("سازگاری بررسی نشده است. بعد از انتخاب مسیر، وضعیت ماژول‌ها را به‌روزرسانی کنید.",
                    "Eligibility is unverified. After selecting a route, refresh module status."),
            };
            var processDetail = found.LastPrimaryObservation switch
            {
                DesktopPrimaryLifecycle.Starting =>
                    FoxUi.T("شروع هسته دیده شده ولی مرحلهٔ آماده ثبت نشده است. اگر ادامه داشت، وضعیت را دوباره بررسی کنید.",
                        "The process started but readiness was not observed. If this continues, inspect again."),
                DesktopPrimaryLifecycle.ReadyPointReached =>
                    FoxUi.T("هسته به مرحلهٔ آماده رسیده بود. دسترسی اینترنت یا عملکرد شبکه از این وضعیت مشخص نمی‌شود.",
                        "The core previously reached its ready point. This does not establish Internet access or network performance."),
                DesktopPrimaryLifecycle.ObservedExitBeforeReady =>
                    FoxUi.T("هسته پیش از مرحلهٔ آماده خارج شد. نصب هسته و سازگاری پروفایل را بررسی کنید.",
                        "The core exited before readiness. Check the core installation and profile compatibility."),
                DesktopPrimaryLifecycle.ObservedExitAfterReady =>
                    FoxUi.T("هسته پس از مرحلهٔ آماده خارج شد. اگر تکرار شد، لاگ برنامه را روی دستگاه بررسی کنید.",
                        "The core exited after readiness. If this repeats, review the app logs locally."),
                _ => FoxUi.T("شروع فعال یا خروج ثبت‌شده‌ای برای نمایش نیست.", "There is no active startup or recorded exit to show."),
            };
            route.Text = FoxUi.T("مسیر انتخابی در زمان بررسی: ", "Selected route at check: ") + routeDetail;
            process.Text = FoxUi.T("آخرین وضعیت دیده‌شدهٔ هسته: ", "Last observed core state: ") + processDetail;
            route.IsVisible = process.IsVisible = true;
        };
        return card;
    }
}
