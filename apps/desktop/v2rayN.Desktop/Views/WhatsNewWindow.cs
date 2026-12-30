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
    internal const string CurrentVersion = "5.1.97";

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
                ("ارتقای هسته‌های داخلی و قوانین ایران", "به‌روزرسانی Xray 26.12.27، sing-box 1.14.12 و قوانین ایران برای کاهش نیاز به آپدیت دستی پس از نصب."),
                ("بهبود macOS و پنجرهٔ به‌روزرسانی", "رفع متن خطای WebView2 روی macOS همراه با دکمهٔ باز کردن در مرورگر و مسیر جایگزین WKWebView، چیدمان DMG و راهنمای Gatekeeper، و پس‌زمینهٔ مات برای پنجرهٔ به‌روزرسانی."),
                ("نسخهٔ مستقل برای ویندوز قدیمی", "Windows Legacy پرتابل x86 و x64 برای ویندوز ۷ سرویس‌پک ۱ / ۸.۱ با امکانات محدودتر در دسترس است. نسخهٔ مدرن برای ویندوز ۱۰/۱۱ توصیه می‌شود. اجرای واقعی روی ویندوز ۷ هنوز تأیید نشده است."),
            }
            : new (string Title, string Detail)[]
            {
                ("Updated bundled engines and Iran rules", "Updated Xray 26.12.27, sing-box 1.14.12 and Iran routing rules to reduce immediate post-install core updates."),
                ("macOS Fox and updater fixes", "Fixed Windows WebView2 error text on macOS with external-browser fallback and minimal WKWebView retry, added /Applications DMG layout + Gatekeeper guide, and made the update dialog opaque."),
                ("Separate edition for older Windows", "Portable Windows Legacy x86 and x64 targets Windows 7 SP1 / 8.1 with fewer features. Use the modern edition on Windows 10/11. Actual Windows 7 execution has not been verified."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("حفظ تنظیمات و شروع مطمئن‌تر", "تنظیمات نامعتبر دیگر بی‌اطلاع با پیش‌فرض‌ها جایگزین نمی‌شوند و تنظیمات قدیمی بهتر مدیریت می‌شوند."),
                ("رفع خطای WebView2 و ویندوز ۷/۸.۱", "انتقال پوشهٔ دادهٔ WebView2 از Program Files به مسیر قابل نوشتن کاربر و نمایش راهنمای واضح نسخهٔ Windows Legacy روی ویندوزهای قدیمی."),
                ("پایداری EntryHop", "نتایج قدیمی اسکن دیگر تنظیمات تازه را بازنویسی نمی‌کنند؛ تغییر تنظیمات اتصال از استفادهٔ مجدد کمک‌برنامهٔ ناسازگار جلوگیری می‌کند."),
            }
            : new (string Title, string Detail)[]
            {
                ("Preserved settings and safer startup", "Malformed saved settings are no longer silently replaced with defaults; legacy configuration is handled more safely."),
                ("WebView2 folder and Win 7/8.1 guidance", "Moved WebView2 user-data folder out of Program Files to writable user storage and added clear Windows Legacy startup guidance on older Windows."),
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
