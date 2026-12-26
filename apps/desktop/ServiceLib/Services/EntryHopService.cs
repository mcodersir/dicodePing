using System.Net.NetworkInformation;

namespace ServiceLib.Services;

/// <summary>Owns one managed entry hop and its verified local proxy; never substitutes a direct route.</summary>
public static class EntryHopService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ProcessService? _process;
    private static string _activeKey = "";
    private static int _activePort;
    private static bool _stopping;
    private static CancellationTokenSource? _health;
    public static event Func<Task>? Failed;
    public static string NetworkKey() => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",
        NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up)
            .Select(x => x.Id + ":" + string.Join(",", x.GetIPProperties().GatewayAddresses.Select(g => g.Address))).Order()))));

    internal static readonly string[] DefaultMasqueSnis =
    [
        "android.chat.openai.com",
        "chatgpt.com",
        "grok.com",
        "openai.com",
    ];

    public static IReadOnlyList<string> Candidates(EntryHopItem item)
    {
        var preferH2 = string.Equals(item.ObfuscationMode, "fragment", StringComparison.OrdinalIgnoreCase)
                       || string.Equals(item.TransportPreference, "auto", StringComparison.OrdinalIgnoreCase)
                       || item.ConsecutiveFailures > 0
                       || item.LastTransport?.EndsWith("-h2", StringComparison.Ordinal) == true;

        var list = (item.Kind switch
        {
            "external" => new[] { "external" },
            "usque" => preferH2
                ? new[] { "masque-h2", "l4-masque-h2", "masque-h3", "l4-masque-h3" }
                : new[] { "masque-h3", "masque-h2", "l4-masque-h3", "l4-masque-h2" },
            "psiphon" => new[] { "psiphon-auto" },
            "aether-psiphon" => preferH2
                ? new[] { "masque-h2", "masque-h3", "wireguard" }
                : new[] { "masque-h3", "masque-h2", "wireguard" },
            "aether-tor" => preferH2
                ? new[] { "masque-h2", "masque-h3", "wireguard" }
                : new[] { "masque-h3", "masque-h2", "wireguard" },
            _ => preferH2
                ? new[] { "masque-h2", "gool-masque-h2", "mim-h2", "masque-h3", "wireguard", "gool-classic", "gool-masque-h3", "mim-h3" }
                : new[] { "masque-h3", "masque-h2", "wireguard", "gool-classic", "gool-masque-h3", "gool-masque-h2", "mim-h3", "mim-h2" },
        }).ToList();

        if (!string.IsNullOrEmpty(item.TransportPreference) && item.TransportPreference != "auto" && list.Remove(item.TransportPreference))
            list.Insert(0, item.TransportPreference);
        return list;
    }

    public static async Task EnsureReadyAsync(CoreConfigContext context, CancellationToken token = default, Action<int, int>? onPortRebound = null)
    {
        if (!context.UseEntryHop) return;
        var handshakeViaOverride = ResolveHandshakeViaOverride(context);
        var excludePort = context.ExitUpstreamPort is >= 1024 and <= 65535 ? context.ExitUpstreamPort : (int?)null;
        await EnsureReadyAsync(context.AppConfig, false, token, handshakeViaOverride, excludePort, onPortRebound);
    }

    private static string? ResolveHandshakeViaOverride(CoreConfigContext context) =>
        context.ExitUpstreamPort is >= 1024 and <= 65535
        && context.AppConfig.EntryHopItem.NormalizedChainRole == "exit"
        && string.IsNullOrWhiteSpace(context.AppConfig.EntryHopItem.HandshakeVia)
            ? $"socks5://127.0.0.1:{context.ExitUpstreamPort}" : null;

    // Match the exact helper configuration, not just the generated core JSON
    // (which usually contains only its local SOCKS address and port).
    internal static bool CanReuse(CoreConfigContext context)
    {
        if (!context.UseEntryHop) return true;
        try
        {
            var item = context.AppConfig.EntryHopItem;
            var expected = EntryHopLaunchOptions.ConnectionKey(item, NetworkKey(), ResolveHandshakeViaOverride(context));
            return string.Equals(Volatile.Read(ref _activeKey), expected, StringComparison.Ordinal)
                   && _activePort == item.Port
                   && (item.Kind == "external" || _process is { HasExited: false });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NetworkInformationException)
        {
            return false;
        }
    }

    private static Task<bool> PersistLiveOutcomeAsync(Config runtime, EntryHopLaunchOptions requested) =>
        EntryHopLaunchOptions.PersistRuntimeOutcomeAsync(runtime, requested,
            AppManager.Instance.Config, ConfigHandler.SaveConfig);

    public static int ResolveAvailablePort(EntryHopItem item, bool preserveActive = false, int? excludePort = null)
    {
        var preferred = item.Port is >= 1024 and <= 65535 ? item.Port : 61080;
        if (string.Equals(item.Kind, "external", StringComparison.OrdinalIgnoreCase))
        {
            item.Port = preferred;
            return preferred;
        }
        if (preserveActive && _process is { HasExited: false } && _activePort is >= 1024 and <= 65535 && _activePort != excludePort && preferred == _activePort)
        {
            return _activePort;
        }

        var listeners = IPGlobalProperties.GetIPGlobalProperties();
        var busyPorts = listeners.GetActiveTcpListeners().Select(x => x.Port)
            .Concat(listeners.GetActiveUdpListeners().Select(x => x.Port))
            .ToHashSet();
        if (excludePort is >= 1024 and <= 65535)
            busyPorts.Add(excludePort.Value);

        var candidate = preferred;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var seed = attempt == 0 && !busyPorts.Contains(candidate) ? candidate : 0;
            var free = Utils.GetFreePort(seed);
            if (free is >= 1024 and <= 65535 && !busyPorts.Contains(free))
            {
                if (free != item.Port)
                {
                    Logging.SaveLog($"Entry hop: auto-selected free local port {free} (preferred {item.Port}).");
                    item.Port = free;
                }
                return free;
            }
            busyPorts.Add(free);
        }

        item.Port = preferred;
        return preferred;
    }

    public static async Task EnsureReadyAsync(
        Config config,
        bool rescan = false,
        CancellationToken token = default,
        string? handshakeViaOverride = null,
        int? excludePort = null,
        Action<int, int>? onPortRebound = null)
    {
        await Gate.WaitAsync(token);
        try
        {
            var item = config.EntryHopItem;
            var requested = EntryHopLaunchOptions.Capture(item);
            if (item.Port is < 1024 or > 65535)
            {
                if (string.Equals(item.Kind, "external", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Invalid local proxy port");
                item.Port = 61080;
            }
            var network = NetworkKey();
            var key = EntryHopLaunchOptions.ConnectionKey(item, network, handshakeViaOverride);
            if (!rescan && key == _activeKey && _process is { HasExited: false }) return;
            await StopProcessAsync();
            if (item.Kind == "external")
            {
                await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, token);
                _activePort = item.Port;
                _activeKey = key;
                return;
            }
            // Never take over a port belonging to another program; automatically switch to a free port instead.
            var previousPort = item.Port;
            var resolvedPort = ResolveAvailablePort(item, preserveActive: false, excludePort: excludePort);
            if (resolvedPort != previousPort)
            {
                onPortRebound?.Invoke(previousPort, resolvedPort);
                // Publish the rebound port to the saved settings only after the
                // helper succeeds and the original request is still current.
            }
            key = EntryHopLaunchOptions.ConnectionKey(item, network, handshakeViaOverride);
            var candidates = Candidates(item).ToList();
            if (!rescan && item.ConsecutiveFailures < item.RescanAfterFailures && item.NetworkKey == network && candidates.Remove(item.LastTransport)) candidates.Insert(0, item.LastTransport);
            var successes = new List<(string Transport, string? Sni, long Delay)>();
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
                        await StartAsync(item, candidate, sni, handshakeViaOverride, overall.Token);
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
                        timeout.CancelAfter(TimeSpan.FromSeconds(45));
                        long delay = -1;
                        while (_process is { HasExited: false })
                        {
                            timeout.Token.ThrowIfCancellationRequested();
                            try { delay = await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, timeout.Token); break; }
                            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { throw; }
                            catch { await Task.Delay(700, timeout.Token); }
                        }
                        if (delay < 0) throw new InvalidOperationException("Entry-hop process exited before readiness");
                        successes.Add((candidate, sni, delay));
                        Logging.SaveLog($"Entry hop: {candidate} (sni={sni}) validated through SOCKS ({delay} ms)");
                        if (item.Policy != "best") break;
                    }
                    catch (UsqueRegistrationException ex)
                    {
                        // Registration creates one identity shared by every transport/SNI. Retrying
                        // it for each candidate creates a registration storm and cannot fix the route.
                        Logging.SaveLog("Entry hop: WARP registration stopped; retry manually after checking connectivity", ex);
                        item.ConsecutiveFailures++;
                        throw;
                    }
                    catch (OperationCanceledException) when (overall.IsCancellationRequested) { token.ThrowIfCancellationRequested(); break; }
                    catch (Exception ex) { Logging.SaveLog($"Entry hop: {candidate} (sni={sni}) failed", ex); }
                    await StopProcessAsync();
                }
                if (successes.Count > 0 && item.Policy != "best") break;
            }
            if (successes.Count == 0) { item.ConsecutiveFailures++; throw new InvalidOperationException(ResUI.DicodeEntryFailed); }
            var best = successes.OrderBy(x => x.Delay).First();
            if (_process is null || _process.HasExited || successes.Last().Transport != best.Transport || successes.Last().Sni != best.Sni)
            {
                await StopProcessAsync();
                await StartAsync(item, best.Transport, best.Sni, handshakeViaOverride, token);
                using var ready = CancellationTokenSource.CreateLinkedTokenSource(token);
                ready.CancelAfter(TimeSpan.FromSeconds(30));
                while (true)
                {
                    try { await ProbeAsync(item.Port, config.SpeedTestItem.SpeedPingTestUrl, ready.Token); break; }
                    catch (OperationCanceledException) { throw; }
                    catch { await Task.Delay(700, ready.Token); }
                }
            }
            item.LastTransport = best.Transport;
            item.NetworkKey = network;
            item.ConsecutiveFailures = 0;
            _activePort = item.Port;
            _activeKey = key;
            await PersistLiveOutcomeAsync(config, requested);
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

    internal static bool UsesMasqueSni(string transport) =>
        transport.StartsWith("masque", StringComparison.Ordinal) ||
        transport.Contains("-masque-", StringComparison.Ordinal) ||
        transport.StartsWith("mim-", StringComparison.Ordinal);

    internal static IReadOnlyList<string> GetCandidateSnis(EntryHopItem item, string transport)
    {
        if (!UsesMasqueSni(transport))
            return [string.Empty];

        var raw = string.IsNullOrWhiteSpace(item.MasqueSni) ? "auto" : item.MasqueSni.Trim();
        var expanded = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddUnique(string candidate)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && seen.Add(candidate))
                expanded.Add(candidate);
        }

        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (string.Equals(token, "auto", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var def in DefaultMasqueSnis) AddUnique(def);
            }
            else
            {
                AddUnique(token);
            }
        }

        return expanded.Count > 0 ? expanded : DefaultMasqueSnis;
    }

    internal static string GetAetherRegisterProtocol(string transport) => transport switch
    {
        "wireguard" => "wg",
        "gool-classic" or "gool-masque-h3" or "gool-masque-h2" => "gool",
        "mim-h3" or "mim-h2" => "mim",
        _ => "masque",
    };

    internal static string GetAetherWorkDir() => Utils.GetConfigPath("aether");
    internal static string GetUsqueWorkDir() => Utils.GetConfigPath("usque");

    internal static string GetAetherIdentityPath(string transport) =>
        Path.Combine(GetAetherWorkDir(), $"aether-{GetAetherRegisterProtocol(transport)}-identity.toml");

    internal static string BuildAetherRegisterArgs(
        EntryHopItem item,
        string transport,
        string configPath,
        string? sniOverride = null,
        string? handshakeViaOverride = null)
    {
        var proto = GetAetherRegisterProtocol(transport);
        var args = $"--register {proto} --config {configPath.AppendQuotes()}";
        if (proto is "masque" or "gool" or "mim")
        {
            var sni = ResolveSingleSni(item, transport, sniOverride);
            if (!string.IsNullOrWhiteSpace(sni))
                args += $" --masque-sni {sni.AppendQuotes()}";
        }
            var mappedScan = MapScanMode(item.ScanMode);
            if (mappedScan != "off")
                args += $" --scan {mappedScan}";
            else
                args += " --scan turbo";
            if (item.ObfuscationMode is "fragment")
                args += " --fragment";
            if (!string.IsNullOrWhiteSpace(sniOverride) || UsesMasqueSni(transport))
            {
                // Pre-register already checked SNI; fragmenting ClientHello improves strict ISP API calls too.
            }
            var effectiveVia = !string.IsNullOrWhiteSpace(handshakeViaOverride) ? handshakeViaOverride.Trim() : item.HandshakeVia?.Trim();
            if (!string.IsNullOrWhiteSpace(effectiveVia))
            {
                if (effectiveVia.Contains("://", StringComparison.Ordinal))
                    args += $" --upstream {effectiveVia.AppendQuotes()}";
                else if (transport.EndsWith("-h3", StringComparison.Ordinal))
                    args += $" --handshake-via {effectiveVia.AppendQuotes()}";
            }
            if (item.EnableTlsVerify)
                args += " --tls-verify";
            return args;
    }

    internal static Dictionary<string, string> BuildAetherEnvironment(EntryHopItem item, string transport) => new()
    {
        ["AETHER_MASQUE_HTTP2"] = transport.EndsWith("-h2", StringComparison.Ordinal) ? "1" : "0",
        ["AETHER_MASQUE_MTU"] = "1280",
        ["AETHER_MASQUE_H2_FRAGMENT_SNI"] = item.ObfuscationMode is "fragment" or "noize" or "ech" or "noize+ech" ? "1" : "0",
        ["HTTP_PROXY"] = "", ["HTTPS_PROXY"] = "", ["ALL_PROXY"] = "",
        ["http_proxy"] = "", ["https_proxy"] = "", ["all_proxy"] = "", ["NO_PROXY"] = "*", ["no_proxy"] = "*"
    };

    private static string ResolveSingleSni(EntryHopItem item, string transport, string? sniOverride)
    {
        if (!string.IsNullOrWhiteSpace(sniOverride) && !string.Equals(sniOverride.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            return sniOverride.Trim();
        return GetCandidateSnis(item, transport).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? DefaultMasqueSnis[0];
    }

    public static string MapScanMode(string? scanMode) => scanMode?.Trim().ToLowerInvariant() switch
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
        string? configPath = null,
        string? handshakeViaOverride = null)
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
        if (UsesMasqueSni(transport))
        {
            var sni = !string.IsNullOrWhiteSpace(sniOverride) && !string.Equals(sniOverride.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
                ? sniOverride.Trim()
                : (string.IsNullOrWhiteSpace(item.MasqueSni) || string.Equals(item.MasqueSni.Trim(), "auto", StringComparison.OrdinalIgnoreCase)
                    ? string.Join(",", DefaultMasqueSnis)
                    : item.MasqueSni.Trim());
            args += $" --masque-sni {sni.AppendQuotes()}";
        }
        var effectiveVia = !string.IsNullOrWhiteSpace(handshakeViaOverride) ? handshakeViaOverride.Trim() : item.HandshakeVia?.Trim();
        if (transport.EndsWith("-h2", StringComparison.Ordinal))
        {
            args += " --h2";
            if (!string.IsNullOrWhiteSpace(effectiveVia))
            {
                if (effectiveVia.Contains("://", StringComparison.Ordinal))
                    args += $" --upstream {effectiveVia.AppendQuotes()}";
                else
                    args += $" --handshake-via {effectiveVia.AppendQuotes()}";
            }
        }
        else if (transport.EndsWith("-h3", StringComparison.Ordinal))
        {
            args += " --h3";
            if (!string.IsNullOrWhiteSpace(effectiveVia))
                args += $" --handshake-via {effectiveVia.AppendQuotes()}";
        }
        else if (!string.IsNullOrWhiteSpace(effectiveVia))
        {
            if (effectiveVia.Contains("://", StringComparison.Ordinal))
                args += $" --upstream {effectiveVia.AppendQuotes()}";
            else
                args += $" --handshake-via {effectiveVia.AppendQuotes()}";
        }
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
        var identityConfig = configPath ?? GetAetherIdentityPath(transport);
        args += $"{ipFlag} --quick-reconnect {listener} 127.0.0.1:{item.Port} --config {identityConfig.AppendQuotes()}";
        return args;
    }

    private static async Task StartAsync(EntryHopItem item, string transport, string? sniOverride = null, string? handshakeViaOverride = null, CancellationToken token = default)
    {
        if (item.Kind == "usque")
        {
            await StartUsqueAsync(item, transport, sniOverride, token);
            return;
        }
        var directory = Utils.GetBinPath("", "aether");
        var binary = Path.Combine(directory, Utils.GetExeName("aether"));
        if (!OperatingSystem.IsWindows())
            foreach (var helper in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path) is "aether" or "lyrebird" or "psiphon-tunnel-core")) Utils.SetUnixFileMode(helper);
        if (!File.Exists(binary)) throw new FileNotFoundException(ResUI.DicodeEntryFailed, binary);

        var workDir = GetAetherWorkDir();
        Directory.CreateDirectory(workDir);
        var identityConfig = GetAetherIdentityPath(transport);
        AetherLegacyIdentityAccess.TryRepair(identityConfig);
        var environment = BuildAetherEnvironment(item, transport);

        if (!File.Exists(identityConfig) || new FileInfo(identityConfig).Length == 0)
        {
            if (File.Exists(identityConfig))
                File.Delete(identityConfig);
            var regArgs = BuildAetherRegisterArgs(item, transport, identityConfig, sniOverride, handshakeViaOverride);
            using var reg = new Process
            {
                StartInfo = new ProcessStartInfo(binary, regArgs)
                {
                    WorkingDirectory = workDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
            };
            foreach (var pair in environment)
                reg.StartInfo.Environment[pair.Key] = pair.Value;
            reg.Start();
            using var regCts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            try
            {
                await reg.WaitForExitAsync(regCts.Token);
                if (reg.ExitCode != 0 || !File.Exists(identityConfig) || new FileInfo(identityConfig).Length == 0)
                    Logging.SaveLog($"Entry hop: pre-registration deferred ({GetAetherRegisterProtocol(transport)} exit={reg.ExitCode}); continuing with runtime tunnel registration.");
            }
            catch (OperationCanceledException)
            {
                try { reg.Kill(true); } catch { }
                Logging.SaveLog("Entry hop: pre-registration timed out; continuing with runtime tunnel registration.");
            }
        }

        var psiphon = Path.Combine(directory, "pt", Utils.GetExeName("psiphon-tunnel-core"));
        var args = BuildAetherArgs(item, transport, sniOverride, psiphon, identityConfig, handshakeViaOverride);
        _process = new ProcessService(binary, args, workDir, true, false, environment,
            (_, line) => { Logging.SaveLog("Entry hop: " + line); return Task.CompletedTask; }, outputLogCategory: "Entry hop");
        _process.Exited += exitCode => { if (!_stopping && _activeKey.IsNotEmpty()) { _activeKey = ""; if (Failed is { } failed) _ = failed(); } };
        await _process.StartAsync();
    }

    internal static bool IsValidUsqueIdentityFile(string configPath)
    {
        if (!File.Exists(configPath)) return false;
        try
        {
            if (new FileInfo(configPath).Length == 0) return false;
            var raw = File.ReadAllText(configPath);
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var obj = JsonNode.Parse(raw) as JsonObject;
            if (obj is null || obj.Count == 0) return false;
            // The pinned Usque v5 registration output contains these identity fields.
            // A partial JSON document must never suppress registration or be used as credentials.
            bool Has(string field) => obj[field] is JsonValue value &&
                value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text);
            return Has("private_key") && Has("endpoint_pub_key") && Has("id") && Has("access_token")
                && (Has("endpoint_v4") || Has("endpoint_v6"))
                && (Has("ipv4") || Has("ipv6"));
        }
        catch
        {
            return false;
        }
    }

    internal static string BuildUsqueRegisterArgs(string configPath) =>
        $"-c {configPath.AppendQuotes()} register --accept-tos -n DicodePing";

    internal static string BuildUsqueRunArgs(EntryHopItem item, string transport, string configPath, string? sniOverride = null)
    {
        var isL4 = transport.StartsWith("l4-", StringComparison.Ordinal);
        var args = $"-c {configPath.AppendQuotes()} {(isL4 ? "l4-socks" : "socks")} -b 127.0.0.1 -p {item.Port}";
        if (item.Ipv6Mode == "prefer")
            args += " --ipv6";
        if (!isL4)
        {
            args += " --always-reconnect";
            if (transport.EndsWith("-h2", StringComparison.Ordinal))
                args += " --http2";
            var sni = ResolveSingleSni(item, transport, sniOverride);
            args += $" --sni-address {sni.AppendQuotes()}";
        }
        return args;
    }

    private static async Task StartUsqueAsync(EntryHopItem item, string transport, string? sniOverride, CancellationToken token)
    {
        var directory = Utils.GetBinPath("", "usque");
        var binary = Path.Combine(directory, Utils.GetExeName("usque"));
        if (!OperatingSystem.IsWindows() && File.Exists(binary))
            Utils.SetUnixFileMode(binary);
        if (!File.Exists(binary))
            throw new FileNotFoundException(ResUI.DicodeEntryFailed, binary);

        var workDir = GetUsqueWorkDir();
        Directory.CreateDirectory(workDir);
        var configPath = Path.Combine(workDir, "usque-identity.json");
        var legacyPath = Utils.GetConfigPath("usque-identity.json");


        var environment = new Dictionary<string, string>
        {
            ["HTTP_PROXY"] = "", ["HTTPS_PROXY"] = "", ["ALL_PROXY"] = "",
            ["http_proxy"] = "", ["https_proxy"] = "", ["all_proxy"] = "", ["NO_PROXY"] = "*", ["no_proxy"] = "*",
        };
        await EnsureUsqueIdentityAsync(configPath, async (temporary, ct) =>
        {
            // Recover a complete legacy identity before requesting a new provider account.
            if (IsValidUsqueIdentityFile(legacyPath))
            {
                File.Copy(legacyPath, temporary, overwrite: false);
                return;
            }
            var info = new ProcessStartInfo(binary, BuildUsqueRegisterArgs(temporary))
            {
                WorkingDirectory = workDir,
            };
            foreach (var pair in environment)
                info.Environment[pair.Key] = pair.Value;
            await RunUsqueRegistrationAsync(info, TimeSpan.FromSeconds(25), ct);
        }, token);

        var args = BuildUsqueRunArgs(item, transport, configPath, sniOverride);
        _process = new ProcessService(binary, args, workDir, true, false, environment,
            (_, line) => { Logging.SaveLog("Entry hop (usque): " + line); return Task.CompletedTask; }, outputLogCategory: "Entry hop (usque)");
        _process.Exited += exitCode => { if (!_stopping && _activeKey.IsNotEmpty()) { _activeKey = ""; if (Failed is { } failed) _ = failed(); } };
        await _process.StartAsync();
    }

    internal sealed class UsqueRegistrationException(string message) : InvalidOperationException(message);

    internal static async Task EnsureUsqueIdentityAsync(string configPath,
        Func<string, CancellationToken, Task> register, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsValidUsqueIdentityFile(configPath)) return;
        // Never feed an existing partial file to the helper: its register command
        // prompts on an existing config. Never replace the old file on failure.
        var temporary = configPath + "." + Guid.NewGuid().ToString("N") + ".pending";
        try
        {
            await register(temporary, token);
            token.ThrowIfCancellationRequested();
            if (!IsValidUsqueIdentityFile(temporary))
                throw new UsqueRegistrationException("Usque WARP registration returned an incomplete identity.");
            if (File.Exists(configPath))
                File.Replace(temporary, configPath, configPath + "." + Guid.NewGuid().ToString("N") + ".backup");
            else
                File.Move(temporary, configPath);
        }
        catch (OperationCanceledException) { throw; }
        catch (UsqueRegistrationException) { throw; }
        catch (Exception ex)
        {
            // Fixed category avoids leaking identity-file contents or credentials.
            throw new UsqueRegistrationException($"Usque WARP identity setup failed ({ex.GetType().Name}).");
        }
        finally
        {
            try { File.Delete(temporary); } catch { }
        }
    }

    internal static string? UsqueRegistrationFailureStage(string line)
    {
        // Only allowlisted upstream message prefixes cross the diagnostics boundary.
        // Never persist raw helper stderr: API responses can contain authentication data.
        if (line.Contains("Failed to register:", StringComparison.OrdinalIgnoreCase)) return "provider registration";
        if (line.Contains("Failed to enroll key:", StringComparison.OrdinalIgnoreCase)) return "key enrollment";
        if (line.Contains("Failed to save config:", StringComparison.OrdinalIgnoreCase)) return "identity write";
        if (line.Contains("Failed to generate key pair:", StringComparison.OrdinalIgnoreCase)) return "key generation";
        if (line.Contains("Failed to read response:", StringComparison.OrdinalIgnoreCase)) return "unexpected interactive prompt";
        return null;
    }

    private static async Task<string?> DrainRegistrationOutputAsync(StreamReader stream)
    {
        string? stage = null;
        while (await stream.ReadLineAsync() is { } line)
            stage = UsqueRegistrationFailureStage(line) ?? stage;
        return stage;
    }

    internal static async Task RunUsqueRegistrationAsync(ProcessStartInfo info, TimeSpan timeout, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        using var reg = new Process { StartInfo = info };
        if (!reg.Start()) throw new UsqueRegistrationException("Usque WARP helper could not start.");
        using var regCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        regCts.CancelAfter(timeout);
        reg.StandardInput.Close();
        // Drain both streams concurrently before waiting; otherwise a full OS pipe
        // can block the helper and falsely make a successful registration time out.
        var output = DrainRegistrationOutputAsync(reg.StandardOutput);
        var error = DrainRegistrationOutputAsync(reg.StandardError);
        try
        {
            await reg.WaitForExitAsync(regCts.Token);
            await Task.WhenAll(output, error).WaitAsync(regCts.Token);
            if (reg.ExitCode != 0)
                throw new UsqueRegistrationException($"Usque WARP registration failed ({error.Result ?? output.Result ?? "helper failure"}; exit={reg.ExitCode}).");
        }
        catch (OperationCanceledException)
        {
            try { if (!reg.HasExited) reg.Kill(entireProcessTree: true); } catch { }
            try
            {
                await reg.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                await Task.WhenAll(output, error).WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch { }
            token.ThrowIfCancellationRequested();
            throw new UsqueRegistrationException("Usque WARP registration timed out.");
        }
    }

    private static void StartHealthMonitor(Config config, string key)
    {
        var requested = EntryHopLaunchOptions.Capture(config.EntryHopItem);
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
                    await PersistLiveOutcomeAsync(config, requested);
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
        try { if (_process is not null) { await _process.StopAsync(); _process.Dispose(); _process = null; } _activeKey = ""; _activePort = 0; }
        finally { _stopping = false; }
    }
    public static async Task StopAsync() { await Gate.WaitAsync(); try { await StopProcessAsync(); } finally { Gate.Release(); } }
}
