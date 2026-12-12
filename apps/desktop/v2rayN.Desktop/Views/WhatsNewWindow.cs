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
    internal const string CurrentVersion = "5.1.9";

    internal WhatsNewWindow()
    {
        Name = "whatsNewWindow";
        var isPersian = string.Equals(AppManager.Instance.Config?.UiItem?.CurrentLanguage, "fa", StringComparison.OrdinalIgnoreCase);
        FlowDirection = isPersian ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Title = isPersian ? $"تغییرات نسخهٔ {CurrentVersion}" : $"What’s New in {CurrentVersion}";
        Width = 520;
        Height = 520;
        MinWidth = 320;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var items = isPersian
            ? new (string Title, string Detail)[]
            {
                ("پنجرهٔ قابل تغییر اندازه، DPI و اعلان‌های منظم", "لبه‌های پنجره برای تغییر اندازه فعال شدند، ابعاد پنجره در نمایشگرهای چندگانه و لپ‌تاپ اصلاح شد و اعلان‌ها داخل کادر زیر نوار عنوان نمایش داده می‌شوند."),
                ("بروزرسانی Play-Store‌مانند هسته‌ها در ماژول‌ها", "نصب و بروزرسانی مستقل Xray، sing-box، Aether، Usque، Mihomo و قوانین ایران مستقیم داخل ماژول‌ها بدون نیاز به دانلود دوبارهٔ کل برنامه + بروزرسانی ۴مرحله‌ای برنامه."),
                ("پشتیبانی MASQUE H3/H2 و سایفون CDN", "افزودن هستهٔ Usque (WARP MASQUE H3/H2) و زنجیرهٔ Aether + Psiphon با CDN Fronting."),
                ("حالت پروکسی سیستم و فعال‌شدن ماژول‌ها", "امکان تغییر به پروکسی سیستم بدون نیاز به ادمین/روت و فعال‌سازی کامل ماژول‌ها برای پروفایل‌ها، EntryHop و گروه‌های مسیر."),
                ("رفع نشت موقعیت ایران در روباه", "ترافیک و DNS روباه/WARP اکنون بدون اجبار به عبور مستقیم قوانین ایران از مسیر امن خود عبور می‌کند."),
            }
            : new (string Title, string Detail)[]
            {
                ("Resizable window, DPI & toast fixes", "Fixed NaN/multi-monitor window bounds on laptops, kept resize grips active, and anchored notifications cleanly below the title bar."),
                ("Play-Store-style Core Updates in Modules", "Update Xray, sing-box, Aether, Usque, Mihomo, and Iran routing rules independently inside Modules with SHA-256 verification, plus a 4-step guided app updater."),
                ("MASQUE H3/H2 & Aether Psiphon CDN", "Added Usque WARP MASQUE H3/H2 and Aether + Psiphon chaining with CDN fronting."),
                ("System Proxy module & unlocked Modules", "Toggle OS System Proxy without root/admin and use all connection modules on normal profiles, EntryHop, and route groups."),
                ("WARP / Fox region fix", "Prevented Iran bypass rules and direct DNS overrides from locking Fox/WARP exit traffic to an Iran IP."),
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
                        new TextBlock { Text = desc, Opacity = 0.8, FontSize = 12.5, TextWrapping = TextWrapping.Wrap },
                    }
                }
            };
            stack.Children.Add(card);
        }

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
