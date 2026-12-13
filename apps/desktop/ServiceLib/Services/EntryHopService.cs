using System.Net.NetworkInformation;

namespace ServiceLib.Services;

/// <summary>Owns one managed entry hop and its verified local proxy; never substitutes a direct route.</summary>
public static class EntryHopService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ProcessService? _process;
    private static string _activeKey = "";
    private static bool _stopping;
    private static CancellationTokenSource? _health;
    public static event Func<Task>? Failed;
    public static string NetworkKey() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",
        NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up)
            .Select(x => x.Id + ":" + string.Join(",", x.GetIPProperties().GatewayAddresses.Select(g => g.Address))).Order()))));

    public static IReadOnlyList<string> Candidates(EntryHopItem item)
    {
        var list = (item.Kind switch
        {
            "external" => new[] { "external" },
            "usque" => new[] { "masque-h3", "masque-h2", "l4-masque-h3", "l4-masque-h2" },
            "psiphon" => new[] { "psiphon-auto" },
            "aether-psiphon" => new[] { "masque-h3", "masque-h2", "wireguard" },
            "aether-tor" => new[] { "masque-h3", "masque-h2", "wireguard" },
            _ => new[] { "masque-h3", "masque-h2", "wireguard", "gool-classic", "gool-masque-h3", "gool-masque-h2", "mim-h3", "mim-h2" },
        }).ToList();

        if (!string.IsNullOrEmpty(item.TransportPreference) && item.TransportPreference != "auto" && list.Remove(item.TransportPreference))
            list.Insert(0, item.TransportPreference);
        return list;
    }

    public static async Task EnsureReadyAsync(CoreConfigContext context, CancellationToken token = default)
    {
        if (!context.UseEntryHop) return;
        await EnsureReadyAsync(context.AppConfig, false, token);
    }

    public static async Task EnsureReadyAsync(Config config, bool rescan = false, CancellationToken token = default)
    {
        await Gate.WaitAsync(token);
        try
        {
            var item = config.EntryHopItem;
            if (item.Port is < 1024 or > 65535) throw new InvalidOperationException("Invalid local proxy port");
            var network = NetworkKey();
            var key = $"{item.Kind}:{item.Port}:{item.TransportPreference}:{item.ScanMode}:{item.ObfuscationMode}:{item.NoizeProfile}:{item.HandshakeVia}:{item.Nat64Spec}:{item.OpenerMode}:{item.EnableTlsVerify}:{item.PsiphonMode}:{item.MasqueSni}:{item.Ipv6Mode}:{network}";
            if (!rescan && key == _activeKey && _process is { HasExited: false }) return;
            await StopProcessAsync();
            if (item.Kind == "external")
            {
                await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, token);
                _activeKey = key;
                return;
            }
            // Never take over a port belonging to another program, nor count it as our helper.
            if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port == item.Port))
                throw new InvalidOperationException(ResUI.DicodeEntryPortBusy);
            var candidates = Candidates(item).ToList();
            if (!rescan && item.ConsecutiveFailures < item.RescanAfterFailures && item.NetworkKey == network && candidates.Remove(item.LastTransport)) candidates.Insert(0, item.LastTransport);
            var successes = new List<(string Transport, long Delay)>();
            using var overall = CancellationTokenSource.CreateLinkedTokenSource(token);
            overall.CancelAfter(TimeSpan.FromMinutes(3));
            foreach (var candidate in candidates)
            {
                if (overall.IsCancellationRequested) { token.ThrowIfCancellationRequested(); break; }
                var sniList = GetCandidateSnis(item, candidate);
                foreach (var sni in sniList)
                {
                    if (overall.IsCancellationRequested) { token.ThrowIfCancellationRequested(); break; }
                    try
                    {
                        await StartAsync(item, candidate, sni);
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(40));
                        long delay = -1;
                        while (_process is { HasExited: false })
                        {
                            timeout.Token.ThrowIfCancellationRequested();
                            try { delay = await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, timeout.Token); break; }
                            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { throw; }
                            catch { await Task.Delay(700, timeout.Token); }
                        }
                        if (delay < 0) throw new InvalidOperationException("Entry-hop process exited before readiness");
                        successes.Add((candidate, delay));
                        Logging.SaveLog($"Entry hop: {candidate} (sni={sni}) validated through SOCKS ({delay} ms)");
                        if (item.Policy != "best") break;
                    }
                    catch (OperationCanceledException) when (overall.IsCancellationRequested) { token.ThrowIfCancellationRequested(); break; }
                    catch (Exception ex) { Logging.SaveLog($"Entry hop: {candidate} (sni={sni}) failed", ex); }
                    await StopProcessAsync();
                }
                if (successes.Count > 0 && item.Policy != "best") break;
            }
            if (successes.Count == 0) { item.ConsecutiveFailures++; throw new InvalidOperationException(ResUI.DicodeEntryFailed); }
            var winner = successes.OrderBy(x => x.Delay).First().Transport;
            if (_process is null || _process.HasExited || successes.Last().Transport != winner)
            {
                await StopProcessAsync();
                await StartAsync(item, winner, GetCandidateSnis(item, winner).FirstOrDefault());
                using var ready = CancellationTokenSource.CreateLinkedTokenSource(token);
                ready.CancelAfter(TimeSpan.FromSeconds(40));
                while (true)
                {
                    try { await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, ready.Token); break; }
                    catch (OperationCanceledException) { throw; }
                    catch { await Task.Delay(700, ready.Token); }
                }
            }
            item.LastTransport = winner;
            item.NetworkKey = network;
            item.ConsecutiveFailures = 0;
            _activeKey = key;
            await ConfigHandler.SaveConfig(config);
            StartHealthMonitor(config, key);
        }
        catch { await StopProcessAsync(); throw; }
        finally { Gate.Release(); }
    }

    public static async Task<long> ProbeAsync(int port, string url, CancellationToken token)
    {
        using var handler = new HttpClientHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{port}"), UseProxy = true, AllowAutoRedirect = false };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
        var watch = Stopwatch.StartNew();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode) throw new IOException("Entry-hop data-plane request failed");
        return Math.Max(1, watch.ElapsedMilliseconds);
    }

    private static IReadOnlyList<string> GetCandidateSnis(EntryHopItem item, string transport)
    {
        var primary = string.IsNullOrWhiteSpace(item.MasqueSni) ? "chatgpt.com" : item.MasqueSni.Trim();
        var usesMasque = transport.StartsWith("masque", StringComparison.Ordinal) ||
                         transport.Contains("-masque-", StringComparison.Ordinal) ||
                         transport.StartsWith("mim-", StringComparison.Ordinal);
        if (usesMasque && item.Kind != "usque" && (primary.Contains(',') || string.Equals(primary, "auto", StringComparison.OrdinalIgnoreCase)))
            return [primary];
        if (usesMasque && string.Equals(primary, "chatgpt.com", StringComparison.OrdinalIgnoreCase))
            return [primary, "android.chat.openai.com"];
        if (item.Kind == "usque" && primary.Contains(','))
            return primary.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return [primary];
    }

    internal static string MapScanMode(string? scanMode) => scanMode?.Trim().ToLowerInvariant() switch
    {
        "fast" or "turbo" => "turbo",
        "balanced" => "balanced",
        "deep" or "thorough" => "thorough",
        "verified" => "verified",
        "ironclad" => "ironclad",
        "off" => "off",
        _ => "balanced",
    };

    internal static string BuildAetherArgs(
        EntryHopItem item,
        string transport,
        string? sniOverride = null,
        string? psiphonPath = null,
        string? configPath = null)
    {
        var listener = item.Kind == "aether-psiphon" ? "--psiphon-bind" : item.Kind == "aether-tor" ? "--tor-bind" : "--bind";
        var args = item.Kind == "psiphon" ? "--psiphon-only" : transport switch
        {
            "masque-h3" or "masque-h2" => "--masque",
            "gool-classic" => "--gool-classic",
            "gool-masque-h3" or "gool-masque-h2" => "--gool",
            "mim-h3" or "mim-h2" => "--mim",
            _ => "--wg"
        };
        if (item.Kind == "aether-psiphon") args += " --psiphon";
        if (item.Kind == "aether-tor") args += " --tor";
        if (item.Kind is "psiphon" or "aether-psiphon" && item.PsiphonMode is "direct" or "cdn")
            args += $" --psiphon-mode {item.PsiphonMode}";
        if (transport.StartsWith("masque", StringComparison.Ordinal) || transport.Contains("-masque-", StringComparison.Ordinal) || transport.StartsWith("mim-", StringComparison.Ordinal))
        {
            var sni = string.IsNullOrWhiteSpace(sniOverride)
                ? (string.IsNullOrWhiteSpace(item.MasqueSni) ? "chatgpt.com" : item.MasqueSni.Trim())
                : sniOverride.Trim();
            args += $" --masque-sni {sni.AppendQuotes()}";
        }
        if (!string.IsNullOrWhiteSpace(item.HandshakeVia) && !transport.EndsWith("-h2", StringComparison.Ordinal))
            args += $" --h3 --handshake-via {item.HandshakeVia.Trim().AppendQuotes()}";
        if (transport is "gool-masque-h3" or "gool-masque-h2")
        {
            var nat64 = item.Nat64Spec?.Trim() is "auto" or "NL" or "GB" or "FI" or "US" or "off"
                ? item.Nat64Spec.Trim()
                : "auto";
            args += $" --nat64 {nat64}";
        }
        var opener = item.OpenerMode?.Trim().ToLowerInvariant() is "auto" or "stun" or "quic-v2" or "off"
            ? item.OpenerMode.Trim().ToLowerInvariant()
            : "auto";
        args += $" --opener {opener}";

        var mappedScan = MapScanMode(item.ScanMode);
        if (mappedScan != "off")
            args += $" --scan {mappedScan}";

        var noizeProfile = item.NoizeProfile?.Trim().ToLowerInvariant() is "off" or "light" or "firewall" or "balanced" or "gfw" or "aggressive"
            ? item.NoizeProfile.Trim().ToLowerInvariant()
            : "firewall";
        if (item.ObfuscationMode is "noize" or "noize+ech")
            args += $" --noize {noizeProfile}";
        else
            args += " --noize off";

        if (item.ObfuscationMode is "fragment")
            args += " --fragment";
        if (item.ObfuscationMode is "ech" or "noize+ech")
            args += " --ech auto --ech-dns udp://1.1.1.1 --ech-domain cloudflare-ech.com";

        args += item.EnableTlsVerify ? " --tls-verify" : " --insecure";

        if (!string.IsNullOrWhiteSpace(psiphonPath) && File.Exists(psiphonPath))
            args += " --psiphon-bin " + psiphonPath.AppendQuotes();

        var ipFlag = item.Ipv6Mode switch
        {
            "prefer" => " -6",
            "ipv4" => " -4",
            _ => ""
        };
        var identityConfig = configPath ?? Utils.GetConfigPath("aether-identity.toml");
        args += $"{ipFlag} --quick-reconnect {listener} 127.0.0.1:{item.Port} --config {identityConfig.AppendQuotes()}";
        return args;
    }

    private static async Task StartAsync(EntryHopItem item, string transport, string? sniOverride = null)
    {
        if (item.Kind == "usque")
        {
            await StartUsqueAsync(item, transport, sniOverride);
            return;
        }
        var directory = Utils.GetBinPath("", "aether");
        var binary = Path.Combine(directory, Utils.GetExeName("aether"));
        if (!OperatingSystem.IsWindows())
            foreach (var helper in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path) is "aether" or "lyrebird" or "psiphon-tunnel-core")) Utils.SetUnixFileMode(helper);
        if (!File.Exists(binary)) throw new FileNotFoundException(ResUI.DicodeEntryFailed, binary);
        var psiphon = Path.Combine(directory, "pt", Utils.GetExeName("psiphon-tunnel-core"));
        var args = BuildAetherArgs(item, transport, sniOverride, psiphon);
        var environment = new Dictionary<string, string> {
            ["AETHER_MASQUE_HTTP2"] = transport.EndsWith("-h2", StringComparison.Ordinal) ? "1" : "0",
            ["HTTP_PROXY"] = "", ["HTTPS_PROXY"] = "", ["ALL_PROXY"] = "",
            ["http_proxy"] = "", ["https_proxy"] = "", ["all_proxy"] = "", ["NO_PROXY"] = "*", ["no_proxy"] = "*"
        };
        _process = new ProcessService(binary, args, directory, true, false, environment,
            (_, line) => { Logging.SaveLog("Entry hop: " + line); return Task.CompletedTask; });
        _process.Exited += exitCode => { if (!_stopping && _activeKey.IsNotEmpty()) { _activeKey = ""; if (Failed is { } failed) _ = failed(); } };
        await _process.StartAsync();
    }

    private static async Task StartUsqueAsync(EntryHopItem item, string transport, string? sniOverride = null)
    {
        var directory = Utils.GetBinPath("", "usque");
        var binary = Path.Combine(directory, Utils.GetExeName("usque"));
        if (!OperatingSystem.IsWindows() && File.Exists(binary))
            Utils.SetUnixFileMode(binary);
        if (!File.Exists(binary))
            throw new FileNotFoundException(ResUI.DicodeEntryFailed, binary);

        var configPath = Utils.GetConfigPath("usque-identity.json");
        var environment = new Dictionary<string, string>
        {
            ["HTTP_PROXY"] = "", ["HTTPS_PROXY"] = "", ["ALL_PROXY"] = "",
            ["http_proxy"] = "", ["https_proxy"] = "", ["all_proxy"] = "", ["NO_PROXY"] = "*", ["no_proxy"] = "*",
        };
        if (!File.Exists(configPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            using var reg = new Process
            {
                StartInfo = new ProcessStartInfo(binary, $"-c {configPath.AppendQuotes()} register -n DicodePing")
                {
                    WorkingDirectory = directory,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };
            foreach (var pair in environment)
                reg.StartInfo.Environment[pair.Key] = pair.Value;
            reg.Start();
            using var regCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await reg.WaitForExitAsync(regCts.Token);
            if (reg.ExitCode != 0 || !File.Exists(configPath))
                throw new InvalidOperationException("Usque WARP registration failed.");
        }

        var isL4 = transport.StartsWith("l4-", StringComparison.Ordinal);
        var args = $"-c {configPath.AppendQuotes()} {(isL4 ? "l4-socks" : "socks")} -b 127.0.0.1 -p {item.Port}";
        if (item.Ipv6Mode == "prefer")
            args += " --ipv6";
        if (!isL4)
        {
            args += " --always-reconnect";
            if (transport.EndsWith("-h2", StringComparison.Ordinal))
                args += " --http2";
            var sni = string.IsNullOrWhiteSpace(sniOverride)
                ? (string.IsNullOrWhiteSpace(item.MasqueSni) ? "chatgpt.com" : item.MasqueSni.Trim())
                : sniOverride.Trim();
            args += $" --sni-address {sni.AppendQuotes()}";
        }

        _process = new ProcessService(binary, args, directory, true, false, environment,
            (_, line) => { Logging.SaveLog("Entry hop (usque): " + line); return Task.CompletedTask; });
        _process.Exited += exitCode => { if (!_stopping && _activeKey.IsNotEmpty()) { _activeKey = ""; if (Failed is { } failed) _ = failed(); } };
        await _process.StartAsync();
    }

    private static void StartHealthMonitor(Config config, string key)
    {
        _health?.Cancel(); _health?.Dispose();
        _health = new CancellationTokenSource();
        var token = _health.Token;
        _ = Task.Run(async () => {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), token);
                    if (_activeKey != key) return;
                    var item = config.EntryHopItem;
                    var networkChanged = item.NetworkKey != NetworkKey();
                    if (!networkChanged)
                    {
                        try { await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, token); item.ConsecutiveFailures = 0; continue; }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { Logging.SaveLog("Entry-hop health check", ex); item.ConsecutiveFailures++; }
                        if (item.ConsecutiveFailures < item.RescanAfterFailures) continue;
                    }
                    Logging.SaveLog(networkChanged ? "Entry-hop network changed; reconnecting without direct fallback" : "Entry-hop health failed; rescanning transports");
                    _activeKey = "";
                    await ConfigHandler.SaveConfig(config);
                    if (Failed is { } failed) await failed();
                    return;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Logging.SaveLog("Entry-hop monitor", ex); }
        }, token);
    }

    private static async Task StopProcessAsync()
    {
        _health?.Cancel(); _health?.Dispose(); _health = null;
        _stopping = true;
        try { if (_process is not null) { await _process.StopAsync(); _process.Dispose(); _process = null; } _activeKey = ""; }
        finally { _stopping = false; }
    }
    public static async Task StopAsync() { await Gate.WaitAsync(); try { await StopProcessAsync(); } finally { Gate.Release(); } }
}
