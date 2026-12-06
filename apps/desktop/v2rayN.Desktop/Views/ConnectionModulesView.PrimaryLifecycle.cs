using ServiceLib.Services;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private Border BuildPrimaryLifecycleCard()
    {
        var inspect = new Button
        {
            Name = "modulesInspectPrimaryLifecycle",
            Content = FoxUi.T("دیدن آخرین وضعیت هسته", "Read last core status"),
            IsEnabled = _modules.CanInspectPrimaryLifecycle,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var state = new TextBlock
        {
            Name = "modulesPrimaryLifecycleStatus", TextWrapping = TextWrapping.Wrap, IsVisible = false,
        };
        Avalonia.Automation.AutomationProperties.SetName(inspect, inspect.Content?.ToString());
        var card = Card("◎", "وضعیت محلی هسته", "Local core health",
            "آخرین مرحله‌ای که برنامه از فرایند اصلی هسته دیده است. این ابزار اینترنت را آزمایش نمی‌کند و اتصال را تغییر نمی‌دهد.",
            "Shows the last state observed for the app's primary core process. This does not test the Internet or change the connection.", inspect);
        ((StackPanel)card.Child!).Children.Add(state);
        inspect.Click += (_, _) =>
        {
            state.Text = _modules.InspectPrimaryLifecycle() switch
            {
                DesktopPrimaryLifecycle.Starting => FoxUi.T(
                    "آخرین وضعیت: شروع فرایند هسته ثبت شده، اما هنوز به مرحلهٔ آماده نرسیده است.",
                    "Last observation: the core started but has not reached its ready point."),
                DesktopPrimaryLifecycle.ReadyPointReached => FoxUi.T(
                    "آخرین وضعیت: هسته به مرحلهٔ آماده رسیده بود. دسترسی اینترنت با این بررسی تأیید نمی‌شود.",
                    "Last observation: the core reached its ready point. This does not confirm Internet access."),
                DesktopPrimaryLifecycle.ObservedExitBeforeReady => FoxUi.T(
                    "آخرین وضعیت: هسته پیش از آماده شدن خارج شد. نصب بودن هسته و انتخاب کانفیگ را بررسی کنید.",
                    "Last observation: the core exited before it was ready. Check the core installation and selected configuration."),
                DesktopPrimaryLifecycle.ObservedExitAfterReady => FoxUi.T(
                    "آخرین وضعیت: هسته پس از آماده شدن خارج شد. اگر تکرار شد، لاگ برنامه را روی دستگاه بررسی کنید.",
                    "Last observation: the core exited after it was ready. If it repeats, review the app logs locally."),
                DesktopPrimaryLifecycle.NoActiveObservation => FoxUi.T(
                    "در حال حاضر وضعیت شروع یا خروجی برای نمایش وجود ندارد.",
                    "There is no active startup or recorded exit to show."),
                _ => FoxUi.T("این بررسی در محیط فعلی در دسترس نیست.", "This check is not available in the current environment."),
            };
            state.IsVisible = true;
        };
        return card;
    }
}
