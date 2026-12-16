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
                FoxUi.T("Aether v2.5 (MASQUE / Gool / Noize)", "Aether v2.5 (MASQUE / Gool / Noize)"),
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
        var chainRoles = new[] { "entry", "exit", "standalone" };
        var chainRole = new ComboBox
        {
            ItemsSource = new[]
            {
                FoxUi.T("ورودی — عبور سرور از روی WARP (پیش‌فرض)", "Entry — Tunnel server via WARP (Default)"),
                FoxUi.T("خروجی — WARP به عنوان خروج نهایی (زنجیرهٔ Proton + WARP)", "Exit — WARP as final exit (Proton + WARP chain)"),
                FoxUi.T("مستقل — اتصال مستقیم WARP بدون نیاز به سرور خارجی", "Standalone — Bare WARP without external server"),
            },
            SelectedIndex = Math.Max(0, Array.IndexOf(chainRoles, item.NormalizedChainRole)),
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
        var normalizedScan = EntryHopService.MapScanMode(item.ScanMode);
        var scanModes = new[] { "turbo", "balanced", "thorough", "verified", "ironclad", "off" };
        var scanLabels = new[]
        {
            FoxUi.T("توربو (سریع)", "Turbo (Fast)"),
            FoxUi.T("متعادل (پیشنهادی)", "Balanced (Recommended)"),
            FoxUi.T("عمیق (Thorough)", "Thorough (Deep scan)"),
            FoxUi.T("تأییدشده (Verified)", "Verified"),
            FoxUi.T("سرسخت (Ironclad - اینترنت بسیار محدود)", "Ironclad (Strictest networks)"),
            FoxUi.T("بدون اسکن", "Off"),
        };
        var scanMode = new ComboBox
        {
            ItemsSource = scanLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(scanModes, normalizedScan)),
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
        var noizeProfiles = new[] { "off", "light", "firewall", "balanced", "gfw", "aggressive" };
        var noizeLabels = new[]
        {
            FoxUi.T("خاموش (off)", "Off"),
            FoxUi.T("سبک (light)", "Light"),
            FoxUi.T("فایروال (firewall - پیش‌فرض)", "Firewall (Default)"),
            FoxUi.T("متعادل (balanced)", "Balanced"),
            FoxUi.T("ضد DPI شدید (gfw)", "GFW (Strict DPI)"),
            FoxUi.T("حداکثری (aggressive)", "Aggressive"),
        };
        var noizeProfile = new ComboBox
        {
            ItemsSource = noizeLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(noizeProfiles, string.IsNullOrWhiteSpace(item.NoizeProfile) ? "firewall" : item.NoizeProfile)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var openerModes = new[] { "auto", "stun", "quic-v2", "off" };
        var openerLabels = new[]
        {
            FoxUi.T("خودکار (auto)", "Auto"),
            "STUN",
            "QUIC v2",
            FoxUi.T("خاموش (off)", "Off"),
        };
        var openerMode = new ComboBox
        {
            ItemsSource = openerLabels,
            SelectedIndex = Math.Max(0, Array.IndexOf(openerModes, string.IsNullOrWhiteSpace(item.OpenerMode) ? "auto" : item.OpenerMode)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var nat64Specs = new[] { "auto", "NL", "GB", "FI", "US", "off" };
        var nat64Spec = new ComboBox
        {
            ItemsSource = new[] { "auto", "NL", "GB", "FI", "US", "off" },
            SelectedIndex = Math.Max(0, Array.IndexOf(nat64Specs, string.IsNullOrWhiteSpace(item.Nat64Spec) ? "auto" : item.Nat64Spec)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var handshakeVia = new TextBox
        {
            Text = item.HandshakeVia ?? "",
            PlaceholderText = FoxUi.T("مثال: DE یا NL یا socks5://127.0.0.1:10808", "e.g. DE, NL, or socks5://127.0.0.1:10808"),
            FlowDirection = FlowDirection.LeftToRight,
        };
        var enableTlsVerify = new CheckBox
        {
            Content = FoxUi.T("تأیید سخت‌گیرانهٔ گواهی TLS (--tls-verify)", "Strict TLS certificate verification (--tls-verify)"),
            IsChecked = item.EnableTlsVerify,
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
            Text = string.IsNullOrWhiteSpace(item.MasqueSni) ? "android.chat.openai.com,chatgpt.com,grok.com,openai.com" : item.MasqueSni,
            PlaceholderText = "android.chat.openai.com,chatgpt.com,grok.com,openai.com  |  auto",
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

        var status = new TextBlock
        {
            Name = "EntryHopWizardStatus",
            Text = string.IsNullOrWhiteSpace(item.LastTransport)
                ? FoxUi.T("آماده برای تست و ذخیره.", "Ready to test and save.")
                : item.LastTransport,
            TextWrapping = TextWrapping.Wrap,
        };
        var save = new Button { Name = "EntryHopSaveButton", Content = ResUI.TbConfirm, HorizontalAlignment = HorizontalAlignment.Stretch };
        var scan = new Button { Name = "EntryHopTestButton", Content = FoxUi.T("تست زندهٔ مسیر ورود", "Live test entry hop"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var discover = new Button { Name = "EntryHopDiscoverButton", Content = ResUI.DicodeDiscoverMask, HorizontalAlignment = HorizontalAlignment.Stretch };

        void ApplyPreset(string presetName, string targetKind, string targetRole, string targetTransport, string targetScan, string targetObfs, string targetNoize, string targetOpener, string targetHandshake, string targetNat64, string targetSni)
        {
            enabled.IsChecked = true;
            kind.SelectedIndex = Math.Max(0, Array.IndexOf(kinds, targetKind));
            chainRole.SelectedIndex = Math.Max(0, Array.IndexOf(chainRoles, targetRole));
            transport.SelectedIndex = Math.Max(0, Array.IndexOf(transports, targetTransport));
            scanMode.SelectedIndex = Math.Max(0, Array.IndexOf(scanModes, targetScan));
            obfsMode.SelectedIndex = Math.Max(0, Array.IndexOf(obfsModes, targetObfs));
            noizeProfile.SelectedIndex = Math.Max(0, Array.IndexOf(noizeProfiles, targetNoize));
            openerMode.SelectedIndex = Math.Max(0, Array.IndexOf(openerModes, targetOpener));
            handshakeVia.Text = targetHandshake;
            nat64Spec.SelectedIndex = Math.Max(0, Array.IndexOf(nat64Specs, targetNat64));
            masqueSni.Text = targetSni;
            status.Text = FoxUi.T($"پیش‌تنظیم «{presetName}» اعمال شد. مرحله ۲ را بررسی یا به مرحله ۳ برای تست بروید.",
                $"Preset \"{presetName}\" applied. Review Step 2 or proceed to Step 3 to test.");
        }

        var presetIrancell = new Button { Content = FoxUi.T("ایرانسل (MASQUE H2 + chatgpt.com)", "Irancell (MASQUE H2 + chatgpt.com)") };
        presetIrancell.Click += (_, _) => ApplyPreset("Irancell", "aether", "entry", "masque-h2", "thorough", "noize+ech", "gfw", "stun", "", "auto", "chatgpt.com");

        var presetMci = new Button { Content = FoxUi.T("همراه اول (MASQUE H2 + grok.com)", "MCI (MASQUE H2 + grok.com)") };
        presetMci.Click += (_, _) => ApplyPreset("MCI", "aether", "entry", "masque-h2", "thorough", "noize+ech", "gfw", "stun", "", "auto", "grok.com");

        var presetStandalone = new Button { Content = FoxUi.T("WARP مستقل (بدون سرور خارجی)", "Bare WARP (Standalone)") };
        presetStandalone.Click += (_, _) => ApplyPreset("Bare WARP", "aether", "standalone", "masque-h2", "balanced", "noize", "firewall", "auto", "", "auto", "android.chat.openai.com,chatgpt.com,grok.com,openai.com");

        var presetProtonWarp = new Button { Content = FoxUi.T("زنجیرهٔ Proton + WARP (خروجی)", "Proton + WARP Chain (Exit)") };
        presetProtonWarp.Click += (_, _) => ApplyPreset("Proton + WARP", "aether", "exit", "masque-h2", "balanced", "noize", "firewall", "auto", "", "auto", "android.chat.openai.com,chatgpt.com,grok.com,openai.com");

        var presetForeign = new Button { Content = FoxUi.T("خروج خارجی (H3 Handshake-Via DE)", "Foreign Exit (H3 Handshake-Via DE)") };
        presetForeign.Click += (_, _) => ApplyPreset("Foreign Exit DE", "aether", "entry", "masque-h3", "balanced", "noize", "firewall", "auto", "DE", "auto", "android.chat.openai.com,chatgpt.com,grok.com,openai.com");

        var presetGool = new Button { Content = FoxUi.T("Gool NAT64 (دوطبقه + NAT64)", "Gool NAT64") };
        presetGool.Click += (_, _) => ApplyPreset("Gool NAT64", "aether", "entry", "gool-masque-h3", "balanced", "noize", "firewall", "auto", "", "auto", "chatgpt.com");

        var presetClassicWarp = new Button { Content = FoxUi.T("WARP کلاسیک (WireGuard)", "Classic WARP (WireGuard)") };
        presetClassicWarp.Click += (_, _) => ApplyPreset("Classic WARP", "aether", "entry", "wireguard", "turbo", "noize", "firewall", "auto", "", "auto", "chatgpt.com");

        var presetUsque = new Button { Content = FoxUi.T("Usque سریع (MASQUE H2)", "Usque (Fast MASQUE H2)") };
        presetUsque.Click += (_, _) => ApplyPreset("Usque", "usque", "entry", "masque-h2", "balanced", "default", "off", "auto", "", "auto", "android.chat.openai.com,chatgpt.com,grok.com,openai.com");

        var presetPsiphon = new Button { Content = "Psiphon" };
        presetPsiphon.Click += (_, _) => ApplyPreset("Psiphon", "psiphon", "entry", "auto", "balanced", "default", "off", "auto", "", "auto", "chatgpt.com");

        var presetsWrap = new WrapPanel
        {
            ItemSpacing = 6,
            LineSpacing = 6,
            Children = { presetIrancell, presetMci, presetStandalone, presetProtonWarp, presetForeign, presetGool, presetClassicWarp, presetUsque, presetPsiphon },
        };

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
                    var usquePath = Path.Combine(Utils.GetConfigPath("usque"), "usque-identity.json");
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
            var selectedKind = kinds[Math.Max(0, kind.SelectedIndex)];
            int parsed;
            var rawPort = port.Text?.Trim();
            if (string.IsNullOrWhiteSpace(rawPort) || rawPort == "0")
            {
                if (selectedKind == "external") { status.Text = ResUI.DicodeEntryPortBusy; return false; }
                parsed = EntryHopService.ResolveAvailablePort(new EntryHopItem { Kind = selectedKind, Port = 61080 });
                port.Text = parsed.ToString();
            }
            else if (!int.TryParse(rawPort, out parsed) || parsed is < 1024 or > 65535)
            {
                if (selectedKind == "external") { status.Text = ResUI.DicodeEntryPortBusy; return false; }
                parsed = EntryHopService.ResolveAvailablePort(new EntryHopItem { Kind = selectedKind, Port = 61080 });
                port.Text = parsed.ToString();
            }
            else if (selectedKind != "external")
            {
                parsed = EntryHopService.ResolveAvailablePort(new EntryHopItem { Kind = selectedKind, Port = parsed }, preserveActive: true);
                port.Text = parsed.ToString();
            }
            var selectedRole = chainRoles[Math.Max(0, chainRole.SelectedIndex)];
            var profileId = selectedRole != "standalone" && scope.SelectedIndex == 0 ? main.ProfilesViewModel.SelectedProfile?.IndexId : "";
            var subscriptionId = selectedRole != "standalone" && scope.SelectedIndex == 1 ? main.ProfilesViewModel.SelectedSub?.Id : "";
            if (selectedRole != "standalone" && ((scope.SelectedIndex == 0 && profileId.IsNullOrEmpty()) || (scope.SelectedIndex == 1 && subscriptionId.IsNullOrEmpty())))
            { status.Text = ResUI.PleaseSelectServer; return false; }
            item.Enabled = enabled.IsChecked == true;
            item.Kind = selectedKind;
            item.ChainRole = selectedRole;
            item.ProfileId = profileId ?? "";
            item.SubscriptionId = subscriptionId ?? "";
            item.Port = parsed;
            item.RescanAfterFailures = (int)(failures.Value ?? 3);
            item.Policy = policy.SelectedIndex == 1 ? "best" : "first";
            item.Ipv6Mode = ipv6Modes[Math.Max(0, ipv6Mode.SelectedIndex)];
            item.TransportPreference = transports[Math.Max(0, transport.SelectedIndex)];
            item.ScanMode = scanModes[Math.Max(0, scanMode.SelectedIndex)];
            item.ObfuscationMode = obfsModes[Math.Max(0, obfsMode.SelectedIndex)];
            item.NoizeProfile = noizeProfiles[Math.Max(0, noizeProfile.SelectedIndex)];
            item.OpenerMode = openerModes[Math.Max(0, openerMode.SelectedIndex)];
            item.HandshakeVia = handshakeVia.Text?.Trim() ?? "";
            item.Nat64Spec = nat64Specs[Math.Max(0, nat64Spec.SelectedIndex)];
            item.EnableTlsVerify = enableTlsVerify.IsChecked == true;
            item.PsiphonMode = psiphonModes[Math.Max(0, psiphonMode.SelectedIndex)];
            item.MasqueSni = string.IsNullOrWhiteSpace(masqueSni.Text) ? "android.chat.openai.com,chatgpt.com,grok.com,openai.com" : masqueSni.Text.Trim();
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
            catch (Exception ex) { Logging.SaveLog("Entry-hop scan", ex); status.Text = ResUI.DicodeEntryFailed + (string.IsNullOrWhiteSpace(ex.Message) ? "" : $" ({ex.Message})"); }
            finally { scanCancellation = null; scan.IsEnabled = true; save.IsEnabled = true; discover.IsEnabled = true; }
        };

        var step1Panel = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Section(
                    FoxUi.T("مرحله ۱ از ۳ — انتخاب پیش‌تنظیم و فعال‌سازی", "Step 1 of 3 — Preset & activation"),
                    FoxUi.T("یک پیش‌تنظیم آماده انتخاب کنید یا موتور ورودی را به دلخواه تنظیم کنید.", "Pick a one-click preset or choose the entry-hop engine manually."),
                    enabled,
                    Field(FoxUi.T("پیش‌تنظیم‌های یک‌کلیک", "One-click presets"), FoxUi.T("بسته به اپراتور یا شبکه، بهترین ترکیب را انتخاب کنید.", "Quickly configure recommended Aether v2.5 / Usque / Psiphon parameters."), presetsWrap),
                    Field(FoxUi.T("موتور لایهٔ ورودی", "Entry engine"), FoxUi.T("Aether v2.5 گزینه‌های ضد فیلتر و Noize پیشرفته‌تری دارد؛ Usque برای MASQUE خالص سبک‌تر است.", "Aether v2.5 offers Noize/Handshake-Via/NAT64; Usque is lightweight for pure MASQUE."), kind),
                    Field(FoxUi.T("نقش در زنجیره (Chain Role)", "Chain role"), FoxUi.T("مستقل برای اتصال مستقیم WARP بدون سرور، یا خروجی برای زنجیرهٔ Proton + WARP.", "Use Standalone for direct bare WARP, or Exit for Proton + WARP chaining."), chainRole),
                    Field(FoxUi.T("دامنهٔ اعمال", "Apply to"), FoxUi.T("نکته: گره‌های Fox در حالت خروجی قابل زنجیره‌شدن با WARP هستند.", "Note: Fox nodes can chain with WARP in Exit role; Custom configs keep their own routing."), scope),
                    Field(FoxUi.T("اولویت انتخاب مسیر", "Selection policy"), FoxUi.T("اولین مسیر سالم سریع‌تر وصل می‌شود.", "First working route connects fastest."), policy))
            }
        };

        var step2Panel = new StackPanel
        {
            Spacing = 12,
            IsVisible = false,
            Children =
            {
                Section(
                    FoxUi.T("مرحله ۲ از ۳ — زنجیره و تنظیمات انتقال", "Step 2 of 3 — Chain target & transport tuning"),
                    FoxUi.T("پروتکل، پروفایل Noize، Opener، Handshake-Via و SNI چندگانه را تنظیم کنید.", "Tune transport, Noize profile, Opener, Handshake-Via, NAT64, and multi-SNI."),
                    Field(FoxUi.T("پروتکل انتقال", "Transport"), "", transport),
                    Field(FoxUi.T("عمق اسکن شبکه", "Network scan"), "", scanMode),
                    Field(FoxUi.T("پنهان‌کاری (Obfuscation)", "Obfuscation"), "", obfsMode),
                    Field(FoxUi.T("پروفایل Noize (--noize)", "Noize profile (--noize)"), FoxUi.T("برای ایرانسل/مخابرات گزینهٔ gfw یا firewall پیشنهاد می‌شود.", "Recommended: gfw or firewall for strict DPI networks."), noizeProfile),
                    Field(FoxUi.T("حالت بازکردن اتصال (--opener)", "Opener mode (--opener)"), FoxUi.T("STUN یا QUIC v2 برای عبور از محدودیت UDP.", "STUN or QUIC v2 helps traverse restrictive NAT/UDP filtering."), openerMode),
                    Field(FoxUi.T("مسیر Handshake-Via (--handshake-via)", "Handshake-Via (--handshake-via)"), FoxUi.T("کد کشور (مثل DE/NL) یا نشانی پروکسی مانند \u2066socks5://127.0.0.1:10808\u2069 (برای H3).", "Country code (e.g. DE, NL) or proxy URL for H3 handshake."), handshakeVia),
                    Field(FoxUi.T("تنظیم NAT64 (برای Gool)", "NAT64 spec (for Gool)"), "", nat64Spec),
                    Field(FoxUi.T("دامنهٔ SNI برای MASQUE", "MASQUE SNI"), FoxUi.T("می‌توانید چند دامنه با ویرگول بنویسید (\u2066chatgpt.com,www.cloudflare.com\u2069) یا \u2066auto\u2069.", "Supports comma-separated SNIs (\u2066chatgpt.com,www.cloudflare.com\u2069) or \u2066auto\u2069."), masqueSni),
                    Field(FoxUi.T("پشتیبانی IPv6", "IPv6 preference"), "", ipv6Mode),
                    enableTlsVerify,
                    Field(FoxUi.T("حالت سایفون", "Psiphon mode"), "", psiphonMode),
                    Field(ResUI.DicodeEntryPort, FoxUi.T("پورت محلی SOCKS5 برای اتصال زنجیره‌ای.", "Local SOCKS5 port for chaining."), port),
                    Field(ResUI.DicodeEntryFailureThreshold, "", failures)),
                Section(
                    FoxUi.T("ورود سریع کانفیگ MASQUE (اختیاری)", "Quick import MASQUE JSON / URI (optional)"),
                    FoxUi.T("اگر فایل هویت JSON یا لینک آماده دارید اینجا وارد کنید.", "Paste an existing usque JSON identity or masque:// URI."),
                    masqueImportInput,
                    importBtn),
            }
        };

        var actionRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 8, Children = { scan, discover } };
        Grid.SetColumn(discover, 1);

        var step3Panel = new StackPanel
        {
            Spacing = 12,
            IsVisible = false,
            Children =
            {
                Section(
                    FoxUi.T("مرحله ۳ از ۳ — تست زنده و ذخیره", "Step 3 of 3 — Live test & save"),
                    FoxUi.T("پیش از ذخیره می‌توانید مسیر ورود را به صورت زنده آزمایش کنید.", "Run a live test to confirm SOCKS readiness before saving."),
                    new Border
                    {
                        Classes = { "DicodeCard" },
                        Padding = new Thickness(12),
                        CornerRadius = new CornerRadius(10),
                        Child = status,
                    },
                    actionRow,
                    save)
            }
        };

        var step1Tab = new Button { Content = FoxUi.T("۱. پیش‌تنظیم", "1. Preset") };
        var step2Tab = new Button { Content = FoxUi.T("۲. تنظیمات انتقال", "2. Transport") };
        var step3Tab = new Button { Content = FoxUi.T("۳. تست و ذخیره", "3. Test & Save") };
        var prevBtn = new Button { Content = FoxUi.T("مرحله قبل", "Back"), IsEnabled = false };
        var nextBtn = new Button { Content = FoxUi.T("مرحله بعد", "Next") };
        var currentStep = 0;

        void SetStep(int step)
        {
            currentStep = Math.Clamp(step, 0, 2);
            step1Panel.IsVisible = currentStep == 0;
            step2Panel.IsVisible = currentStep == 1;
            step3Panel.IsVisible = currentStep == 2;
            prevBtn.IsEnabled = currentStep > 0;
            nextBtn.IsEnabled = currentStep < 2;
            step1Tab.Opacity = currentStep == 0 ? 1.0 : 0.65;
            step2Tab.Opacity = currentStep == 1 ? 1.0 : 0.65;
            step3Tab.Opacity = currentStep == 2 ? 1.0 : 0.65;
        }

        step1Tab.Click += (_, _) => SetStep(0);
        step2Tab.Click += (_, _) => SetStep(1);
        step3Tab.Click += (_, _) => SetStep(2);
        prevBtn.Click += (_, _) => SetStep(currentStep - 1);
        nextBtn.Click += (_, _) => SetStep(currentStep + 1);
        SetStep(0);

        var stepHeader = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { step1Tab, step2Tab, step3Tab } };
        var wizardFooter = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Children = { prevBtn, nextBtn },
        };
        Grid.SetColumn(nextBtn, 2);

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
                    stepHeader,
                    step1Panel,
                    step2Panel,
                    step3Panel,
                    wizardFooter,
                }
            }
        };
    }
}
