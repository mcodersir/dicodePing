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
    internal const string CurrentVersion = "5.1.95";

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
                ("بروزرسانی هسته‌ها، قوانین ایران و مسیریابی هوشمند", "ارتقای هسته‌های ارتباطی (از جمله Xray و Aether)، بروزرسانی قوانین مسیریابی ایران و باز شدن کامل کلیدهای «مسیریابی ایران» و شبکهٔ محلی در بخش ماژول‌ها."),
                ("پشتیبانی UDP در روباه برای تماس‌های صوتی و تصویری", "افزودن تونل UDP روی HTTP/2 و بهبود رلهٔ WARP در روباه برای عملکرد روان‌تر تماس‌های تلگرام و دیسکورد."),
                ("لاگ‌گیری ناهمگام بدون هنگ و بستهٔ کامل عیب‌یابی", "ثبت غیرمسدودکنندهٔ لاگ‌ها همراه با نگهداری فایل‌های قدیمی‌تر و گنجاندن همهٔ آن‌ها در فایل ZIP گزارش خطا."),
                ("انتخاب خودکار پورت آزاد و سازگاری با ویندوز ۷ و ۸.۱", "جلوگیری از تداخل پورت‌های محلی و پشتیبانی اجرای روان روی ویندوز ۷ سرویس‌پک ۱، ویندوز ۸.۱ و نسخه‌های ۳۲بیتی."),
            }
            : new (string Title, string Detail)[]
            {
                ("Updated Cores, Geo-Rules & Smart Iran Routing", "Updated bundled engines (including Xray and Aether) and Iran routing rules, with unlocked Smart Iran Routing and LAN module controls."),
                ("Fox UDP Support for Voice & Video Calls", "Added UDP-over-HTTP/2 framing and WARP UDP relay improvements in the Fox helper for Telegram and Discord calls."),
                ("Async Non-Blocking Logging & Full Diagnostics ZIP", "Moved log writes to an async background queue, preserved rotated log history, and included older logs inside exported diagnostic ZIPs."),
                ("Auto Free-Port Binding & Windows 7 / 8.1 Support", "Automatically avoids occupied local ports on startup and improves compatibility with Windows 7 SP1 and Windows 8.1 systems."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("توقف تست خودکار پیش‌فرض و اتصال ناخواستهٔ استارتاپ", "تست خودکار اولیه به‌صورت پیش‌فرض غیرفعال شد و دیگر هنگام باز شدن برنامه اتصال ناخواسته به یکی از سرورهای Dicode Config Checker برقرار نمی‌شود."),
                ("رفع قفل ماژول‌ها، امنیت مسیر قوانین و نشت منابع", "رفع خاکستری‌ماندن ماژول‌های مسیریابی ایران/LAN، اعتبارسنجی امن نام فایل‌های قوانین و آزادسازی کامل هندلرهای شبکه."),
            }
            : new (string Title, string Detail)[]
            {
                ("Disabled Default Auto-Test & Unwanted Startup Auto-Connect", "Turned off default auto-testing and stopped Desktop from automatically connecting to a Dicode Config Checker server at launch."),
                ("Fixed Locked Module Toggles, Rule-Set Path Validation & Leaks", "Unlocked Iran routing and LAN switches, validated rule-set SRS filenames strictly, and fixed HTTP handler disposal."),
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
