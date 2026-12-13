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
    internal const string CurrentVersion = "5.1.92";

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
                ("هستهٔ Aether v2.5.0 و جادوگر ۳ مرحله‌ای لایهٔ ورودی", "پشتیبانی کامل از پروفایل‌های Noize، حالت‌های Opener، Handshake-Via، NAT64، چند دامنهٔ SNI و چیدمان گام‌به‌گام با پیش‌تنظیم‌های آماده برای ایرانسل و مخابرات."),
                ("باز کردن یک‌کلیک Google Maps با GPS جعلی", "اجرای مستقیم مرورگر کروم/اج با پورت دیباگ CDP و همگام‌سازی خودکار مجوز و مختصات موقعیت در بخش ماژول‌ها و آزمایشگاه GPS."),
            }
            : new (string Title, string Detail)[]
            {
                ("Aether v2.5.0 & 3-step EntryHop wizard", "Full support for Noize profiles, Opener modes, Handshake-Via, NAT64, multi-SNI lists, and a guided 3-step wizard with one-click presets."),
                ("1-click spoofed GPS Google Maps launcher", "Launch Chrome/Edge/Brave with isolated CDP debugging, automatic geolocation permission grant, and live coordinate syncing."),
            };

        var bugFixes = isPersian
            ? new (string Title, string Detail)[]
            {
                ("اصلاح آرگومان‌های Aether، زنجیره‌سازی Fox و تشخیص نسخه", "رفع پرچم‌های --version، --noize <profile>، --ech auto و مسیر aether-identity.toml همراه با سازگاری کامل با گره‌های Fox SOCKS و کانفیگ‌های سفارشی."),
                ("رفع گیرکردن نوار پیشرفت GeoIP / GeoSite", "همگام‌سازی دقیق وضعیت پیشرفت در بروزرسانی هسته‌ها و قوانین تا نوار وضعیت پس از اتمام دانلود کاملاً پنهان شود."),
                ("کاهش اسپم لاگ Xray و بهبود اعلان‌ها و راست‌به‌چپ", "محدودسازی بررسی پردازش به تانل، مسدودسازی SSDP/Multicast، پس‌زمینهٔ خوانا و فاصلهٔ صحیح اعلان‌ها، جداسازی برچسب [پروتکل] در RTL، ویرایشگر اشتراک پاسخ‌گو و رفع اسکرول اضافی تنظیمات."),
            }
            : new (string Title, string Detail)[]
            {
                ("Aether CLI flags, Fox chaining & version check", "Fixed --version, --noize <profile>, --ech auto, scan-mode mapping, and aether-identity.toml path, plus seamless Fox SOCKS & custom profile handling."),
                ("Fixed stuck GeoIP / GeoSite progress bar", "Resolved async IProgress ordering races so completed or up-to-date core store rows always clear and hide their progress bars."),
                ("Reduced Xray log spam, cleaner toasts & RTL polish", "Scoped TUN process lookups, blocked SSDP/multicast in System Proxy, added opaque toast surfaces with dynamic header clearance, isolated RTL [ConfigType] badges, and tightened Settings & SubEditWindow layouts."),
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
