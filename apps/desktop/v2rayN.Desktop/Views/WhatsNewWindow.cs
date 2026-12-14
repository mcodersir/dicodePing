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
    internal const string CurrentVersion = "5.1.93";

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
                ("حالت مستقل WARP و زنجیرهٔ خروج (Proton + WARP)", "پشتیبانی کامل از حالت مستقل بدون سرور خارجی، انتخاب نقش زنجیره (ورودی / خروجی / مستقل) و پیش‌تنظیم‌های ایرانسل، همراه اول و زنجیرهٔ خروجی."),
                ("نصب خودکار WebView2 و پیش‌نیازهای مرورگر داخلی", "بررسی خودکار رجیستری و دانلود مستقیم Microsoft Edge WebView2 در ویندوز به همراه دکمهٔ نصب یک‌کلیک WebKitGTK/XWayland در لینوکس."),
                ("بروزرسانی هسته‌های پایه", "ارتقای نسخه‌های پین‌شدهٔ Xray (\u206626.12.14\u2069)، Mihomo (\u20661.19.35\u2069)، Usque (\u20665.0.0\u2069) و Aether (\u20662.5.0\u2069)."),
            }
            : new (string Title, string Detail)[]
            {
                ("Standalone Bare WARP & WARP-as-Exit Chaining", "Added standalone WARP mode (no external server required), selectable Chain Role (entry / exit / standalone), and Proton + WARP / operator presets."),
                ("Auto-Install WebView2 & Embedded Browser Bootstrapper", "Automatically detects, downloads, and installs Microsoft Edge WebView2 on Windows, with one-click pkexec WebKitGTK/XWayland setup on Linux."),
                ("Core Runtime Pin Updates", "Updated pinned versions for Xray (26.12.14), Mihomo (1.19.35), Usque (5.0.0), and Aether (2.5.0)."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("رفع خطای اتصال مستقیم WARP، ثبت‌نام Aether/Usque و SNIها", "حل خطای «No terminal proxy outbound for entry hop»، ثبت هویت خودکار Aether، پوشهٔ کاری قابل‌نوشتن، پذیرش خودکار قوانین Usque، ترمیم JSON خراب و بسط SNIهای چندگانه و اولویت H2."),
                ("پایداری مسیر داده، بستن پنجره در Wayland و ایمنی SQLite/قوانین", "ثبات مسیر داده در ویندوز با دسترسی ادمین، کمینه‌سازی امن در Wayland بدون تری، اعتبارسنجی نام فایل‌های .srs، پارامتری‌کردن کوئری‌های SQLite و بهینه‌سازی پروکسی macOS/RAS."),
            }
            : new (string Title, string Detail)[]
            {
                ("Fixed Bare WARP, Aether/Usque Registration & SNI Expansion", "Resolved 'No terminal proxy outbound for entry hop', added writable working dirs, Aether --register flow, Usque --accept-tos & corrupt JSON recovery, explicit --h2/--h3, and comma/auto SNI expansion."),
                ("Data Directory Stability, Wayland Close & Security Hardening", "Consistent LocalAppData path when elevated on Windows, safe minimize on Wayland without tray, .srs path traversal protection, parameterized SQLite queries, and cleaner RAS/macOS proxy updates."),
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
