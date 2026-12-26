using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ServiceLib.Handler;
using ServiceLib.Manager;

namespace v2rayN.Desktop.Views;

internal sealed class WhatsNewWindow : Window
{
    internal const string CurrentVersion = "5.1.96";

    internal WhatsNewWindow()
    {
        Name = "whatsNewWindow";
        var isPersian = string.Equals(AppManager.Instance.Config?.UiItem?.CurrentLanguage, "fa", StringComparison.OrdinalIgnoreCase);
        FoxUi.BindFlowDirection(this);
        Title = isPersian ? $"تغییرات نسخهٔ {CurrentVersion}" : $"What’s New in {CurrentVersion}";
        Width = 540;
        Height = 560;
        MinWidth = 320;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var newFeatures = isPersian
            ? new (string Title, string Detail)[]
            {
                ("ارتقای هسته‌ها و قوانین مسیریابی", "به‌روزرسانی Xray، sing-box، Mihomo، Aether و داده‌های Geo و اصلاح سازگاری مسیریابی با تغییرات بررسی‌شده PattN."),
                ("کاهش مصرف منابع", "آزادسازی منابع موقت رابط و شبکه و کاهش تخصیص حافظه در پردازش آمار اتصال؛ تنظیمات اتصال و مسیرها بدون کاهش قابلیت حفظ شده‌اند."),
                ("نسخهٔ مستقل برای ویندوز قدیمی", "Windows Legacy پرتابل x86 و x64 برای ویندوز ۷ سرویس‌پک ۱ / ۸.۱ با امکانات محدودتر در دسترس است. نسخهٔ مدرن برای ویندوز ۱۰/۱۱ توصیه می‌شود. اجرای واقعی روی ویندوز ۷ هنوز تأیید نشده است."),
            }
            : new (string Title, string Detail)[]
            {
                ("Updated engines and routing rules", "Updated Xray, sing-box, Mihomo, Aether and Geo rules, with reviewed PattN routing compatibility fixes."),
                ("Reduced resource use", "Release transient UI and network resources and reduce traffic-stat allocations while retaining connection settings and routing features."),
                ("Separate edition for older Windows", "Portable Windows Legacy x86 and x64 targets Windows 7 SP1 / 8.1 with fewer features. Use the modern edition on Windows 10/11. Actual Windows 7 execution has not been verified."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("حفظ تنظیمات و شروع مطمئن‌تر", "تنظیمات نامعتبر دیگر بی‌اطلاع با پیش‌فرض‌ها جایگزین نمی‌شوند و تنظیمات قدیمی بهتر مدیریت می‌شوند."),
                ("نمایش و تغییر نشست واقعی", "رفع انتخاب هسته یا پروفایل اشتباه، جلوگیری از استفادهٔ نشست قبلی پس از انتخاب پروفایل جدید و حفظ مسیر سالم قبلی هنگام خطای شروع مسیر تازه."),
                ("پایداری EntryHop", "نتایج قدیمی اسکن دیگر تنظیمات تازه را بازنویسی نمی‌کنند؛ تغییر تنظیمات اتصال از استفادهٔ مجدد کمک‌برنامهٔ ناسازگار جلوگیری می‌کند."),
            }
            : new (string Title, string Detail)[]
            {
                ("Preserved settings and safer startup", "Malformed saved settings are no longer silently replaced with defaults; legacy configuration is handled more safely."),
                ("Correct active connection state", "Fixed incorrect selected core/profile and reuse of a stale session after changing profiles. Retain the previous healthy runtime if a new context cannot start."),
                ("EntryHop stability", "An old scan cannot overwrite newer configuration; changing connection settings prevents reuse of an incompatible helper."),
            };

        var stack = new StackPanel { Spacing = 10, Margin = new Thickness(18, 12) };
        stack.Children.Add(new TextBlock
        {
            Text = isPersian ? $"دیکد پینگ {CurrentVersion}" : $"DicodePing {CurrentVersion}",
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        stack.Children.Add(new TextBlock
        {
            Text = isPersian ? "تغییرات کلیدی این نسخه روی دسکتاپ:" : "Key updates in this desktop release:",
            Opacity = 0.78,
            TextWrapping = TextWrapping.Wrap,
        });

        void AddSection(string sectionTitle, (string Title, string Detail)[] items)
        {
            stack.Children.Add(new TextBlock
            {
                Text = sectionTitle,
                FontSize = 15,
                FontWeight = FontWeight.SemiBold,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
            foreach (var (head, desc) in items)
            {
                var card = new Border
                {
                    Classes = { "DicodeCard" },
                    Padding = new Thickness(12),
                    CornerRadius = new CornerRadius(14),
                    Child = new StackPanel
                    {
                        Spacing = 4,
                        Children =
                        {
                            new TextBlock { Text = head, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                            new TextBlock { Text = desc, Opacity = 0.82, Classes = { "DicodeCaption" }, TextWrapping = TextWrapping.Wrap },
                        }
                    }
                };
                stack.Children.Add(card);
            }
        }

        AddSection(isPersian ? "رفع باگ‌ها" : "Bug Fixes", bugFixes);
        AddSection(isPersian ? "قابلیت‌های جدید" : "New Features", newFeatures);

        var ok = new Button
        {
            Name = "WhatsNewCloseButton",
            Content = isPersian ? "متوجه شدم" : "Got it",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            MinHeight = 40,
        };
        ok.Click += (_, _) => Close();

        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 12) };
        layout.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = stack });
        var footer = new Border { Padding = new Thickness(18, 8, 18, 0), Child = ok };
        Grid.SetRow(footer, 1);
        layout.Children.Add(footer);
        Content = layout;
    }

    internal static bool ShouldShow(Config? config)
    {
        if (config?.GuiItem is null || Design.IsDesignMode)
            return false;
        if (string.Equals(Environment.GetEnvironmentVariable("DICODE_DISABLE_WHATS_NEW"), "1", StringComparison.Ordinal))
            return false;
        var args = Environment.GetCommandLineArgs();
        if (args.Any(a => a.StartsWith("--desktop-", StringComparison.Ordinal) || a.StartsWith("--fox-", StringComparison.Ordinal)))
            return false;
        return !string.Equals(config.GuiItem.LastSeenWhatsNewVersion, CurrentVersion, StringComparison.Ordinal);
    }

    internal static async Task ShowIfNeededAsync(Window owner, Config? config)
    {
        if (!ShouldShow(config) || config?.GuiItem is null)
            return;
        config.GuiItem.LastSeenWhatsNewVersion = CurrentVersion;
        await ConfigHandler.SaveConfig(config);
        await new WhatsNewWindow().ShowDialog(owner);
    }
}
