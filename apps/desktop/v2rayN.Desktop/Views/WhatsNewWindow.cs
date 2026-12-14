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
    internal const string CurrentVersion = "5.1.94";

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
                ("اتصال خودکار WARP دسکتاپ برای روباه و Smart Connect", "پشتیبانی خودکار از فال‌بک WARP روی مخابرات و ایرانسل هنگام ورود به حساب موزیلا، اتصال روباه و Smart Connect در تمامی نسخه‌های نصب‌شده و پرتابل."),
                ("تغییر واقعی GPS سیستم ویندوز و مرورگرها", "افزودن دکمهٔ درخواست دسترسی و اعمال موقعیت پیش‌فرض سیستم ویندوز همراه با هماهنگ‌سازی فایرفاکس، کرومیوم و مرورگر داخلی."),
                ("پشتیبانی مستقل WARP و توصیف ساده‌تر ماژول‌ها", "افزودن ماژول پشتیبان خودکار WARP و بازنویسی توضیحات ساده و کاربردی در بخش ماژول‌ها."),
            }
            : new (string Title, string Detail)[]
            {
                ("Desktop Auto-WARP Fallback for Fox & Smart Connect", "Automatic WARP fallback across Mozilla sign-in, Fox VPN, and Smart Connect on strict ISPs for both installer and portable Desktop builds."),
                ("Real Windows Default Location & Firefox GPS Override", "Added one-click OS location permission grant, Windows Default Location COM updates, and automatic Firefox user.js geolocation sync."),
                ("Clearer Modules UX & Standalone WARP Connection", "Added Auto-WARP fallback module toggle and simplified everyday descriptions across connection modules."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("رفع خطای ERR_TUNNEL_CONNECTION_FAILED و بریدگی پنجرهٔ روباه", "توسعهٔ دامنه‌های مجاز ورود موزیلا، تونل‌زدن خودکار درخواست‌های مسدودشده از WARP و اصلاح نمایش راست‌به‌چپ پنجرهٔ مرورگر روی لپ‌تاپ‌ها."),
                ("رفع باقی‌ماندن آی‌پی ایران و خطاهای شروع TUN / مسیر ورودی", "جلوگیری از ارسال مستقیم در حالت فیلتر دامنهٔ خالی، بازتلاش خودکار خطای ساخت تونل Wintun و رفع مشکل اتصال WARP مستقل."),
            }
            : new (string Title, string Detail)[]
            {
                ("Fixed Mozilla Sign-In ERR_TUNNEL_CONNECTION_FAILED & RTL Clipping", "Expanded sign-in captcha/CDN allowlist, added automatic WARP dialing fallback, clamped Fox browser window bounds, and fixed RTL clipping."),
                ("Fixed Iran-IP Direct Bypass, Wintun Startup & Standalone WARP", "Guarded empty 'only' domain filter mode against silent direct routing, retried Wintun tunnel creation errors, and fixed standalone EntryHop launch."),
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
