using ServiceLib.Services;

namespace v2rayN.Desktop.Views;

internal sealed partial class ConnectionModulesView
{
    private const string IranRoutingSearchTerms =
        "مسیریابی هوشمند ایران مسیریابی ایران مسیر ایران iran smart routing iran routing geoip geosite";

    private StackPanel BuildIranRoutingGuidance()
    {
        var title = Text("مسیریابی ایران", "Iran routing", 15);
        title.FontWeight = FontWeight.SemiBold;
        var description = Text(
            "برای مرور یا انتخاب سیاست ایران، دکمهٔ تنظیمات مسیریابی بالا را بزنید. بررسی زیر فقط انتخاب ذخیره‌شده را می‌خواند و چیزی را اعمال نمی‌کند.",
            "Use Routing settings above to review or select the Iran policy. The check below reads the saved selection without applying anything.", 13);
        var selected = Text("سیاست ذخیره‌شده هنوز خوانده نشده است.", "Saved policy not checked yet.", 13);
        selected.Name = "modulesIranRoutingSavedSummary";
        var check = new Button
        {
            Name = "modulesIranRoutingReadSelected",
            Content = FoxUi.T("خواندن سیاست ذخیره‌شده", "Read saved routing policy"),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        Avalonia.Automation.AutomationProperties.SetName(check, check.Content?.ToString());
        check.Click += async (_, _) =>
        {
            if (!check.IsEnabled) return;
            check.IsEnabled = false;
            try
            {
                selected.Text = FormatIranSavedPolicy(await DesktopIranRoutingSavedPolicy.ReadAsync());
            }
            finally
            {
                check.IsEnabled = true;
            }
        };
        var limit = Text(
            "این نتیجه نه مسیر اتصال فعلی را تأیید می‌کند، نه فایل‌های جغرافیایی یا ترافیک را بررسی می‌کند. کانفیگ واردشده دست‌نخورده می‌ماند.",
            "This does not confirm the active connection, geodata availability, or traffic. Imported configurations are not changed.", 12);
        return new StackPanel { Spacing = 5, Children = { title, description, check, selected, limit } };
    }

    private static string FormatIranSavedPolicy(DesktopIranSavedSelection selected) => selected switch
    {
        DesktopIranSavedSelection.RegionalDirectEntries => FoxUi.T(
            "آخرین بررسی: مجموعهٔ قانونِ ذخیره‌شده، ورودی مستقیم برای دامنهٔ .ir، دستهٔ ایران و IP ایران دارد.",
            "Last check: the saved ruleset contains direct entries for .ir, the Iran domain category, and Iranian IP ranges."),
        DesktopIranSavedSelection.PartialRegionalDirectEntries => FoxUi.T(
            "آخرین بررسی: فقط بخشی از ورودی‌های مستقیم ایران در مجموعهٔ ذخیره‌شده وجود دارد.",
            "Last check: the saved ruleset contains only some Iran direct entries."),
        DesktopIranSavedSelection.NoUnconditionalRegionalDirectEntries => FoxUi.T(
            "آخرین بررسی: در مجموعهٔ ذخیره‌شده ورودی مستقیمِ بدون قید برای ایران پیدا نشد.",
            "Last check: no unconditional Iran direct entries were found in the saved ruleset."),
        DesktopIranSavedSelection.NoUniqueSelection => FoxUi.T(
            "آخرین بررسی: یک مجموعهٔ قانون ذخیره‌شده و مشخص پیدا نشد.",
            "Last check: no single saved ruleset was selected."),
        _ => FoxUi.T(
            "آخرین بررسی: خواندن سیاست ذخیره‌شده ممکن نبود.", "Last check: the saved policy could not be read."),
    };
}
