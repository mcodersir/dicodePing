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
    internal const string CurrentVersion = "5.1.91";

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

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("پایداری آپدیت هسته‌ها و برنامه", "حل مشکل خطای ۴۰۴ یا عدم وجود هش SHA-256 (مانند Aether و نسخه‌های آزمایشی sing-box)، مدیریت قفل پردازش‌های در حال اجرا در ویندوز و همگام‌سازی پس‌زمینهٔ GeoIP/GeoSite بدون باز شدن مودال مزاحم."),
                ("رفع به هم‌ریختگی راست‌به‌چپ (RTL) و اعلان‌ها", "اصلاح نمایش معکوس و کشیدگی حروف در اعلان‌ها (Toast)، باکس‌های جست‌وجو، شمارنده‌های ترافیک، پنجره‌های روش اتصال و لیست‌های بازشو در تم‌های روشن مانند کویر."),
                ("اصلاح چک‌باکس، فونت و پنجره‌های تنظیمات", "حذف پس‌زمینهٔ اضافی چک‌باکس‌ها، اعمال فوری و یکدست تغییر اندازهٔ فونت در کل برنامه و پاسخ‌گو شدن ویرایشگر سرور (AddServer) و صفحهٔ گزارش‌ها."),
            }
            : new (string Title, string Detail)[]
            {
                ("Reliable core & app updater", "Fixed 404/prerelease asset matching (e.g. Aether & sing-box), added sibling checksum & archive-integrity verification, safer Windows binary unlocking, and silent background GeoIP/GeoSite updates."),
                ("RTL, BiDi, toast & Desert theme contrast", "Fixed mirrored toast notifications, RTL input alignment, isolated numeric traffic counters, and readable ComboBox hover/selection contrast on light themes like Desert."),
                ("CheckBox, instant font sizing & responsive dialogs", "Cleaned up CheckBox styling, made font-size changes apply across the entire UI immediately, and fixed horizontal clipping in the server editor and Reports toolbar."),
            };

        var newFeatures = isPersian
            ? new (string Title, string Detail)[]
            {
                ("جعل موقعیت واقعی GPS در ماژول‌ها", "تطبیق خودکار مختصات موقعیت با IP خروج یا انتخاب شهر دلخواه روی نقشهٔ آفلاین با اعمال روی مرورگر داخلی و جلسات Chromium (CDP)."),
                ("تنظیمات ساده‌شدهٔ MASQUE و IPv6", "چیدمان شفاف‌تر برای WARP/MASQUE/Aether با دامنهٔ SNI پیش‌فرض chatgpt.com، پشتیبانی IPv6 و واردکردن سریع کانفیگ JSON/URI."),
                ("اعمال فوری سوئیچ‌های ماژول‌ها", "تغییر وضعیت ماژول‌ها بلافاصله ذخیره می‌شود و در صورت فعال بودن اتصال، بدون نیاز به تازه‌سازی دستی اعمال می‌گردد."),
            }
            : new (string Title, string Detail)[]
            {
                ("Real GPS Spoofing in Modules -> Tools", "Automatically sync browser geolocation with your Exit IP location or pick a custom city/offline map coordinate, enforced in embedded WebView and Chromium (CDP) sessions."),
                ("Simplified MASQUE / WARP / Aether route setup", "Cleaner grouped layout with default chatgpt.com SNI (plus fallback), IPv6 preference, and quick MASQUE JSON/URI import."),
                ("Instant module switching", "Module toggles now save and apply immediately (with live reload when connected) without requiring a manual status refresh."),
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
