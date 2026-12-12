using ServiceLib.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
        Title = ResUI.DicodeEntryTitle; Width = 620; Height = 560; MinWidth = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var enabled = new CheckBox { Content = ResUI.DicodeEntryEnable, IsChecked = item.Enabled };
        var kinds = new[] { "aether", "usque", "psiphon", "aether-psiphon", "aether-tor", "external" };
        var kind = new ComboBox { ItemsSource = new[] { "Aether (WARP / Gool / MiM)", "Usque (WARP MASQUE)", "Psiphon", "Aether → Psiphon", "Aether → Tor", ResUI.DicodeEntryExternal }, SelectedIndex = Math.Max(0, Array.IndexOf(kinds, item.Kind)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var scope = new ComboBox { ItemsSource = new[] { ResUI.DicodeEntryProfile, ResUI.DicodeEntrySubscription, ResUI.DicodeEntryAll }, SelectedIndex = item.ProfileId.IsNotEmpty() ? 0 : item.SubscriptionId.IsNotEmpty() ? 1 : 2, HorizontalAlignment = HorizontalAlignment.Stretch };
        var policy = new ComboBox { ItemsSource = new[] { ResUI.DicodeEntryFirst, ResUI.DicodeEntryBest }, SelectedIndex = item.Policy == "best" ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var transports = new[] { "auto", "masque-h3", "masque-h2", "l4-masque-h3", "l4-masque-h2", "wireguard", "gool-masque-h3", "gool-classic", "mim-h3" };
        var transportLabels = new[]
        {
            FoxUi.T("خودکار (MASQUE/WARP/Gool)", "Auto (MASQUE/WARP/Gool)"),
            "MASQUE H3",
            "MASQUE H2",
            "WARP L4 Proxy (H3)",
            "WARP L4 Proxy (H2)",
            "WARP WireGuard",
            "WARP Gool (MASQUE H3)",
            "WARP Gool Classic",
            "MASQUE MiM H3",
        };
        var transport = new ComboBox { ItemsSource = transportLabels, SelectedIndex = Math.Max(0, Array.IndexOf(transports, item.TransportPreference)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var scanModes = new[] { "balanced", "fast", "deep", "off" };
        var scanLabels = new[]
        {
            FoxUi.T("اسکن متعادل", "Scan: Balanced"),
            FoxUi.T("اسکن سریع", "Scan: Fast"),
            FoxUi.T("اسکن عمیق (شرایط سخت)", "Scan: Deep (restricted network)"),
            FoxUi.T("بدون اسکن", "Scan: Off"),
        };
        var scanMode = new ComboBox { ItemsSource = scanLabels, SelectedIndex = Math.Max(0, Array.IndexOf(scanModes, item.ScanMode)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var obfsModes = new[] { "default", "noize", "fragment", "ech", "noize+ech" };
        var obfsLabels = new[]
        {
            FoxUi.T("پنهان‌کاری: پیش‌فرض", "Obfuscation: Default"),
            FoxUi.T("Noize (ضد DPI)", "Noize (anti-DPI)"),
            "TLS Fragment",
            "ECH (cloudflare-ech.com)",
            "Noize + ECH",
        };
        var obfsMode = new ComboBox { ItemsSource = obfsLabels, SelectedIndex = Math.Max(0, Array.IndexOf(obfsModes, item.ObfuscationMode)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var psiphonModes = new[] { "auto", "direct", "cdn" };
        var psiphonLabels = new[]
        {
            FoxUi.T("سایفون: خودکار", "Psiphon: Auto"),
            FoxUi.T("سایفون مستقیم (Direct)", "Psiphon: Direct"),
            FoxUi.T("سایفون با CDN Fronting", "Psiphon: CDN Fronting"),
        };
        var psiphonMode = new ComboBox { ItemsSource = psiphonLabels, SelectedIndex = Math.Max(0, Array.IndexOf(psiphonModes, item.PsiphonMode)), HorizontalAlignment = HorizontalAlignment.Stretch };
        var masqueSni = new TextBox { Text = string.IsNullOrWhiteSpace(item.MasqueSni) ? "android.chat.openai.com" : item.MasqueSni, PlaceholderText = "android.chat.openai.com" };
        var failures = new NumericUpDown { Minimum = 1, Maximum = 10, Value = Math.Clamp(item.RescanAfterFailures, 1, 10), Increment = 1 };
        var port = new TextBox { Text = item.Port.ToString(), PlaceholderText = "61080" };
        var status = new TextBlock { Text = item.LastTransport, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var save = new Button { Content = ResUI.TbConfirm, HorizontalAlignment = HorizontalAlignment.Stretch };
        var scan = new Button { Content = ResUI.DicodeEntryRescan, HorizontalAlignment = HorizontalAlignment.Stretch };
        var discover = new Button { Content = ResUI.DicodeDiscoverMask, HorizontalAlignment = HorizontalAlignment.Stretch };
        discover.Click += async (_, _) => {
            if (scanCancellation is not null) return;
            var selected = main.ProfilesViewModel.SelectedProfile?.IndexId ?? config.IndexId;
            var profile = await AppManager.Instance.GetProfileItem(selected);
            if (profile is null) { status.Text = ResUI.PleaseSelectServer; return; }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90)); scanCancellation = cts;
            discover.IsEnabled = false; scan.IsEnabled = false; save.IsEnabled = false;
            try { await main.ProfilesViewModel.StopDiagnosticsAsync();
                var delay = await FinalMaskDiscovery.DiscoverAsync(config, profile, text => { Avalonia.Threading.Dispatcher.UIThread.Post(() => status.Text = text); return Task.CompletedTask; }, cts.Token);
                status.Text = ResUI.DicodeEntryReady + " · " + delay + " ms"; await main.ProfilesViewModel.RefreshServersBiz();
            } catch (Exception ex) { Logging.SaveLog("FinalMask discovery", ex); status.Text = ex.Message; }
            finally { scanCancellation = null; discover.IsEnabled = true; scan.IsEnabled = true; save.IsEnabled = true; }
        };
        bool Save()
        {
            if (!int.TryParse(port.Text, out var parsed) || parsed is < 1024 or > 65535) { status.Text = ResUI.DicodeEntryPortBusy; return false; }
            var profileId = scope.SelectedIndex == 0 ? main.ProfilesViewModel.SelectedProfile?.IndexId : "";
            var subscriptionId = scope.SelectedIndex == 1 ? main.ProfilesViewModel.SelectedSub?.Id : "";
            if ((scope.SelectedIndex == 0 && profileId.IsNullOrEmpty()) || (scope.SelectedIndex == 1 && subscriptionId.IsNullOrEmpty()))
            { status.Text = ResUI.PleaseSelectServer; return false; }
            item.Enabled = enabled.IsChecked == true; item.Kind = kinds[kind.SelectedIndex];
            item.ProfileId = profileId ?? ""; item.SubscriptionId = subscriptionId ?? "";
            item.Port = parsed; item.RescanAfterFailures = (int)(failures.Value ?? 3); item.Policy = policy.SelectedIndex == 1 ? "best" : "first";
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
        Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(24), Spacing = 14, Children = {
            new TextBlock { Text = ResUI.DicodeEntryTitle, FontSize = 24 },
            new TextBlock { Text = ResUI.DicodeEntryHint, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
            enabled, kind, scope, policy, transport, scanMode, obfsMode, psiphonMode,
            new TextBlock { Text = FoxUi.T("نام میزبان SNI برای MASQUE", "MASQUE SNI") }, masqueSni,
            new TextBlock { Text = ResUI.DicodeEntryFailureThreshold }, failures, new TextBlock { Text = ResUI.DicodeEntryPort }, port, status, scan, discover, save
        } } };
    }
}
