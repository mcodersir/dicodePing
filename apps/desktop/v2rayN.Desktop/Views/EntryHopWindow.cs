using ServiceLib.Services;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using v2rayN.Desktop.Base;

namespace v2rayN.Desktop.Views;

public sealed class EntryHopWindow : Window
{
    public EntryHopWindow(MainWindowViewModel main)
    {
        var config = AppManager.Instance.Config;
        var item = config.EntryHopItem;
        CancellationTokenSource? scanCancellation = null;
        Closed += (_, _) => scanCancellation?.Cancel();
        Title = ResUI.DicodeEntryTitle;
        FoxUi.BindFlowDirection(this);
        Width = 640;
        Height = 640;
        MinWidth = 360;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        static Control Field(string label, string hint, Control input)
        {
            var stack = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                }
            };
            if (!string.IsNullOrWhiteSpace(hint))
            {
                stack.Children.Add(new TextBlock { Text = hint, FontSize = 12, Opacity = 0.72, TextWrapping = TextWrapping.Wrap });
            }
            stack.Children.Add(input);
            return stack;
        }

        static Border Section(string title, string subtitle, params Control[] children)
        {
            var body = new StackPanel { Spacing = 10 };
            body.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            if (!string.IsNullOrWhiteSpace(subtitle))
                body.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap });
            foreach (var child in children)
                body.Children.Add(child);
            return new Border { Classes = { "DicodeCard" }, Padding = new Thickness(14), CornerRadius = new CornerRadius(14), Child = body };
        }

        var enabled = new CheckBox { Content = ResUI.DicodeEntryEnable, IsChecked = item.Enabled };
        var kinds = new[] { "aether", "usque", "psiphon", "aether-psiphon", "aether-tor", "external" };
        var kind = new ComboBox
        {
            ItemsSource = new[]
            {
                FoxUi.T("Aether (WARP / Gool / MiM خودکار)", "Aether (WARP / Gool / MiM auto)"),
                FoxUi.T("Usque (WARP MASQUE سریع)", "Usque (Fast WARP MASQUE)"),
                "Psiphon",
                "Aether → Psiphon",
                "Aether → Tor",
                ResUI.DicodeEntryExternal,
            },
            SelectedIndex = Math.Max(0, Array.IndexOf(kinds, item.Kind)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var scope = new ComboBox
        {
            ItemsSource = new[] { ResUI.DicodeEntryProfile, ResUI.DicodeEntrySubscription, ResUI.DicodeEntryAll },
            SelectedIndex = item.ProfileId.IsNotEmpty() ? 0 : item.SubscriptionId.IsNotEmpty() ? 1 : 2,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var policy = new ComboBox
        {
            ItemsSource = new[] { ResUI.DicodeEntryFirst, ResUI.DicodeEntryBest },
            SelectedIndex = item.Policy == "best" ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var ipv6Modes = new[] { "auto", "prefer", "ipv4" };
        var ipv6Mode = new ComboBox
        {
            ItemsSource = new[]
            {
                FoxUi.T("خودکار (IPv4 + fallback IPv6)", "Auto (IPv4 + IPv6 fallback)"),
                FoxUi.T("اولویت با IPv6", "Prefer IPv6"),
                FoxUi.T("فقط IPv4", "IPv4 only"),
            },
            SelectedIndex = Math.Max(0, Array.IndexOf(ipv6Modes, item.Ipv6Mode)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var transports = new[] { "auto", "masque-h3", "masque-h2", "l4-masque-h3", "l4-masque-h2", "wireguard", "gool-masque-h3", "gool-classic", "mim-h3" };
        var transportLabels = new[]
        {
            FoxUi.T("خودکار (پیشنهادی)", "Auto (Recommended)"),
            "MASQUE H3 (HTTP/3)",
            "MASQUE H2 (HTTP/2)",
            "WARP L4 Proxy (H3)",
            "WARP L4 Proxy (H2)",
            "WARP WireGuard",
            "WARP Gool (MASQUE H3)",
            "WARP Gool Classic",
            "MASQUE MiM H3",
        };
        var transport = new ComboBox
        {
            ItemsSource = transportLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(transports, item.TransportPreference)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var scanModes = new[] { "balanced", "fast", "deep", "off" };
        var scanLabels = new[]
        {
            FoxUi.T("متعادل (پیشنهادی)", "Balanced (Recommended)"),
            FoxUi.T("سریع", "Fast"),
            FoxUi.T("عمیق (اینترنت محدود)", "Deep (Restricted network)"),
            FoxUi.T("بدون اسکن", "Off"),
        };
        var scanMode = new ComboBox
        {
            ItemsSource = scanLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(scanModes, item.ScanMode)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var obfsModes = new[] { "default", "noize", "fragment", "ech", "noize+ech" };
        var obfsLabels = new[]
        {
            FoxUi.T("پیش‌فرض", "Default"),
            FoxUi.T("Noize (ضد فیلترینگ DPI)", "Noize (anti-DPI)"),
            "TLS Fragment",
            "ECH (cloudflare-ech.com)",
            "Noize + ECH",
        };
        var obfsMode = new ComboBox
        {
            ItemsSource = obfsLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(obfsModes, item.ObfuscationMode)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var psiphonModes = new[] { "auto", "direct", "cdn" };
        var psiphonLabels = new[]
        {
            FoxUi.T("خودکار", "Auto"),
            FoxUi.T("مستقیم (Direct)", "Direct"),
            FoxUi.T("CDN Fronting", "CDN Fronting"),
        };
        var psiphonMode = new ComboBox
        {
            ItemsSource = psiphonLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(psiphonModes, item.PsiphonMode)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var masqueSni = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(item.MasqueSni) ? "chatgpt.com" : item.MasqueSni,
            PlaceholderText = "chatgpt.com",
            FlowDirection = FlowDirection.LeftToRight,
        };
        var failures = new NumericUpDown
        {
            Minimum = 1, Maximum = 10,
            Value = Math.Clamp(item.RescanAfterFailures, 1, 10),
            Increment = 1,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var port = new TextBox
        {
            Text = item.Port.ToString(),
            PlaceholderText = "61080",
            FlowDirection = FlowDirection.LeftToRight,
        };

        var masqueImportInput = new TextBox
        {
            AcceptsReturn = true,
            MinHeight = 64,
            MaxHeight = 110,
            FlowDirection = FlowDirection.LeftToRight,
            PlaceholderText = FoxUi.T(
                "لینک masque:// یا warp:// یا JSON هویت usque را اینجا پیست کنید",
                "Paste masque:// or warp:// URI or usque JSON identity here"),
        };
        var importBtn = new Button
        {
            Content = FoxUi.T("اعمال تنظیمات MASQUE", "Import MASQUE config"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var status = new TextBlock { Text = item.LastTransport, TextWrapping = TextWrapping.Wrap };
        var save = new Button { Content = ResUI.TbConfirm, HorizontalAlignment = HorizontalAlignment.Stretch };
        var scan = new Button { Content = ResUI.DicodeEntryRescan, HorizontalAlignment = HorizontalAlignment.Stretch };
        var discover = new Button { Content = ResUI.DicodeDiscoverMask, HorizontalAlignment = HorizontalAlignment.Stretch };

        importBtn.Click += async (_, _) =>
        {
            var raw = (masqueImportInput.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                status.Text = FoxUi.T("ابتدا لینک یا JSON را وارد کنید.", "Paste a URI or JSON config first.");
                return;
            }
            try
            {
                if (raw.StartsWith("{", StringComparison.Ordinal))
                {
                    var node = JsonNode.Parse(raw)?.AsObject() ?? throw new InvalidDataException("Invalid JSON object");
                    if (node["private_key"] is null && node["id"] is null && node["endpoint_v4"] is null && node["endpoint_v6"] is null)
                        throw new InvalidDataException("Missing usque identity fields");
                    var usquePath = Utils.GetConfigPath("usque-identity.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(usquePath)!);
                    await File.WriteAllTextAsync(usquePath, node.ToJsonString());
                    kind.SelectedIndex = Array.IndexOf(kinds, "usque");
                    if (node["endpoint_v6"] is not null && node["endpoint_v4"] is null)
                        ipv6Mode.SelectedIndex = Array.IndexOf(ipv6Modes, "prefer");
                    status.Text = FoxUi.T("هویت MASQUE (JSON) ذخیره و نوع به Usque تنظیم شد.", "MASQUE JSON imported and mode set to Usque.");
                }
                else if (Uri.TryCreate(raw, UriKind.Absolute, out var uri) &&
                         uri.Scheme.ToLowerInvariant() is "masque" or "warp")
                {
                    var query = Utils.ParseQueryString(uri.Query);
                    if (!string.IsNullOrWhiteSpace(query["sni"]))
                        masqueSni.Text = query["sni"]!.Trim();
                    else if (!string.IsNullOrWhiteSpace(uri.Host))
                        masqueSni.Text = uri.Host;
                    if (query["mode"]?.ToLowerInvariant() is "h2" or "http2")
                        transport.SelectedIndex = Array.IndexOf(transports, "masque-h2");
                    else if (query["mode"]?.ToLowerInvariant() is "h3" or "http3")
                        transport.SelectedIndex = Array.IndexOf(transports, "masque-h3");
                    if (query["ipv6"]?.ToLowerInvariant() is "1" or "true" or "prefer")
                        ipv6Mode.SelectedIndex = Array.IndexOf(ipv6Modes, "prefer");
                    if (uri.Port is >= 1024 and <= 65535 && query["localPort"] is null)
                        port.Text = uri.Port.ToString();
                    if (int.TryParse(query["port"], out var qp) && qp is >= 1024 and <= 65535)
                        port.Text = qp.ToString();
                    kind.SelectedIndex = Array.IndexOf(kinds, "usque");
                    status.Text = FoxUi.T("لینک MASQUE اعمال شد.", "MASQUE URI imported.");
                }
                else
                {
                    status.Text = FoxUi.T("فرمت معتبر نیست؛ JSON یا لینک masque:// / warp:// وارد کنید.", "Unsupported format; provide JSON or masque:// / warp:// URI.");
                }
            }
            catch (Exception ex)
            {
                status.Text = FoxUi.T($"خطا در خواندن کانفیگ: {ex.Message}", $"Import failed: {ex.Message}");
            }
        };

        discover.Click += async (_, _) =>
        {
            if (scanCancellation is not null) return;
            var selected = main.ProfilesViewModel.SelectedProfile?.IndexId ?? config.IndexId;
            var profile = await AppManager.Instance.GetProfileItem(selected);
            if (profile is null) { status.Text = ResUI.PleaseSelectServer; return; }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            scanCancellation = cts;
            discover.IsEnabled = false; scan.IsEnabled = false; save.IsEnabled = false;
            try
            {
                await main.ProfilesViewModel.StopDiagnosticsAsync();
                var delay = await FinalMaskDiscovery.DiscoverAsync(config, profile,
                    text => { Avalonia.Threading.Dispatcher.UIThread.Post(() => status.Text = text); return Task.CompletedTask; }, cts.Token);
                status.Text = ResUI.DicodeEntryReady + " · " + delay + " ms";
                await main.ProfilesViewModel.RefreshServersBiz();
            }
            catch (Exception ex) { Logging.SaveLog("FinalMask discovery", ex); status.Text = ex.Message; }
            finally { scanCancellation = null; discover.IsEnabled = true; scan.IsEnabled = true; save.IsEnabled = true; }
        };

        bool Save()
        {
            if (!int.TryParse(port.Text, out var parsed) || parsed is < 1024 or > 65535) { status.Text = ResUI.DicodeEntryPortBusy; return false; }
            var profileId = scope.SelectedIndex == 0 ? main.ProfilesViewModel.SelectedProfile?.IndexId : "";
            var subscriptionId = scope.SelectedIndex == 1 ? main.ProfilesViewModel.SelectedSub?.Id : "";
            if ((scope.SelectedIndex == 0 && profileId.IsNullOrEmpty()) || (scope.SelectedIndex == 1 && subscriptionId.IsNullOrEmpty()))
            { status.Text = ResUI.PleaseSelectServer; return false; }
            item.Enabled = enabled.IsChecked == true;
            item.Kind = kinds[Math.Max(0, kind.SelectedIndex)];
            item.ProfileId = profileId ?? "";
            item.SubscriptionId = subscriptionId ?? "";
            item.Port = parsed;
            item.RescanAfterFailures = (int)(failures.Value ?? 3);
            item.Policy = policy.SelectedIndex == 1 ? "best" : "first";
            item.Ipv6Mode = ipv6Modes[Math.Max(0, ipv6Mode.SelectedIndex)];
            item.TransportPreference = transports[Math.Max(0, transport.SelectedIndex)];
            item.ScanMode = scanModes[Math.Max(0, scanMode.SelectedIndex)];
            item.ObfuscationMode = obfsModes[Math.Max(0, obfsMode.SelectedIndex)];
            item.PsiphonMode = psiphonModes[Math.Max(0, psiphonMode.SelectedIndex)];
            item.MasqueSni = string.IsNullOrWhiteSpace(masqueSni.Text) ? "chatgpt.com" : masqueSni.Text.Trim();
            return true;
        }

        save.Click += async (_, _) => { if (!Save()) return; await ConfigHandler.SaveConfig(config); Close(); };
        scan.Click += async (_, _) =>
        {
            if (scanCancellation is not null || !Save()) return;
            var reconnect = CoreManager.Instance.IsRunning;
            scan.IsEnabled = false; save.IsEnabled = false; discover.IsEnabled = false;
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            scanCancellation = cts;
            try
            {
                await main.ProfilesViewModel.StopDiagnosticsAsync();
                await CoreManager.Instance.CoreStop();
                status.Text = ResUI.DicodeProbeRunning;
                await Task.Run(() => EntryHopService.EnsureReadyAsync(config, true, cts.Token));
                status.Text = ResUI.DicodeEntryReady + " · " + item.LastTransport;
                if (!item.Enabled) await EntryHopService.StopAsync();
                if (reconnect && main.IsConnectionRequested && !cts.IsCancellationRequested) await main.ProfilesViewModel.ConnectSelectedAsync();
            }
            catch (Exception ex) { Logging.SaveLog("Entry-hop scan", ex); status.Text = ResUI.DicodeEntryFailed; }
            finally { scanCancellation = null; scan.IsEnabled = true; save.IsEnabled = true; discover.IsEnabled = true; }
        };

        var actionRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { scan, discover } };
        Grid.SetColumn(discover, 1);

        Content = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = ResUI.DicodeEntryTitle, FontSize = 22, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = ResUI.DicodeEntryHint, Opacity = 0.78, TextWrapping = TextWrapping.Wrap },
                    Section(
                        FoxUi.T("۱. فعال‌سازی و محدودهٔ مسیر", "1. Activation & scope"),
                        FoxUi.T("ترافیک پیش از سرور اصلی از این لایهٔ کمکی عبور می‌کند.", "Route traffic through this entry hop before reaching your main server."),
                        enabled,
                        Field(FoxUi.T("موتور لایهٔ ورودی", "Entry engine"), FoxUi.T("برای WARP MASQUE سریع‌ترین گزینه Usque است؛ Aether گزینه‌های ضد فیلتر بیشتری دارد.", "Usque is fastest for WARP MASQUE; Aether offers extra anti-DPI modes."), kind),
                        Field(FoxUi.T("دامنهٔ اعمال", "Apply to"), FoxUi.T("مشخص کنید برای چه سرورهایی فعال شود.", "Choose which profiles use this entry hop."), scope),
                        Field(FoxUi.T("اولویت انتخاب مسیر", "Selection policy"), FoxUi.T("اولین مسیر سالم سریع‌تر وصل می‌شود.", "First working route connects fastest."), policy),
                        Field(FoxUi.T("پشتیبانی IPv6", "IPv6 preference"), FoxUi.T("در اینترنت‌هایی که IPv4 مسدود است گزینهٔ اولویت IPv6 را انتخاب کنید.", "Use Prefer IPv6 if IPv4 endpoints are throttled."), ipv6Mode),
                        Field(ResUI.DicodeEntryPort, FoxUi.T("پورت محلی SOCKS5 برای اتصال زنجیره‌ای.", "Local SOCKS5 port for chaining."), port)),
                    Section(
                        FoxUi.T("۲. پروتکل، پنهان‌کاری و MASQUE", "2. Transport, anti-DPI & MASQUE"),
                        FoxUi.T("حالت پیش‌فرض برای اکثر شبکه‌ها بدون تغییر کار می‌کند.", "Default values work out of the box on most networks."),
                        Field(FoxUi.T("پروتکل انتقال", "Transport"), "", transport),
                        Field(FoxUi.T("عمق اسکن شبکه", "Network scan"), "", scanMode),
                        Field(FoxUi.T("پنهان‌کاری (Obfuscation)", "Obfuscation"), "", obfsMode),
                        Field(FoxUi.T("حالت سایفون", "Psiphon mode"), "", psiphonMode),
                        Field(FoxUi.T("دامنهٔ SNI برای MASQUE", "MASQUE SNI"), FoxUi.T("پیش‌فرض \u2066chatgpt.com\u2069 (جایگزین: \u2066android.chat.openai.com\u2069).", "Default \u2066chatgpt.com\u2069 (fallback: \u2066android.chat.openai.com\u2069)."), masqueSni),
                        Field(ResUI.DicodeEntryFailureThreshold, "", failures)),
                    Section(
                        FoxUi.T("۳. ورود سریع کانفیگ MASQUE", "3. Quick import MASQUE JSON / URI"),
                        FoxUi.T("اگر فایل هویت JSON یا لینک آماده دارید اینجا وارد کنید.", "Paste an existing usque JSON identity or masque:// URI."),
                        masqueImportInput,
                        importBtn),
                    status,
                    actionRow,
                    save,
                }
            }
        };
    }
}
