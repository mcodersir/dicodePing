namespace ServiceLib.Handler;

public static class ConnectionHandler
{
    private static readonly string _tag = "ConnectionHandler";
    private static readonly AutomaticRouteCheckHistory AutomaticChecks = new();
    internal const int AutomaticSkippedDelay = int.MinValue;

    // Read only: refreshing the Modules view never sends a probe.
    public static AutomaticRouteCheckStatus ReadAutomaticRouteCheckStatus()
    {
        var core = CoreManager.Instance;
        var session = core.SessionId;
        if (!IsRunningForAutomaticHistory(core)) return AutomaticRouteCheckStatus.NoActiveConnection;
        var result = AutomaticChecks.Read(true, session);
        if (!IsRunningForAutomaticHistory(core)) return AutomaticRouteCheckStatus.NoActiveConnection;
        return core.SessionId == session ? result : AutomaticRouteCheckStatus.NoCompletedCheck;
    }

    private static bool IsRunningForAutomaticHistory(CoreManager core)
    {
        // The process may exit or be disposed concurrently. The optional snapshot
        // must never change the result or error of the original connection check.
        try { return core.IsRunning; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public record SanctionProbeResult(bool Accessible, int Passed, int Total, List<(string Name, bool Ok)> Details);

    public static List<SanctionServiceItem> GetSanctionServices()
    {
        var configured = AppManager.Instance.Config.SanctionsItem?.Services;
        return configured is { Count: > 0 }
            ? configured.Where(s => s.Enabled && s.Name.IsNotEmpty() && s.Url.IsNotEmpty()).ToList()
            : SanctionsDefaults.Services;
    }

    public static SanctionProbeResult TestSanctionsAccess(IWebProxy webProxy)
    {
        return TestSanctionsAccessAsync(webProxy).GetAwaiter().GetResult();
    }

    public static async Task<SanctionProbeResult> TestSanctionsAccessAsync(IWebProxy webProxy, CancellationToken cancellationToken = default)
    {
        var services = GetSanctionServices();
        var timeout = AppManager.Instance.Config.SanctionsItem?.TimeoutSeconds is > 0 and <= 30
            ? AppManager.Instance.Config.SanctionsItem.TimeoutSeconds
            : 9;

        using var handler = new HttpClientHandler
        {
            Proxy = webProxy,
            UseProxy = true,
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeout) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DicodePing/4.0 sanctions-probe");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeout + 2));

        async Task<(string Name, bool Ok)> Probe(SanctionServiceItem service)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, service.Url);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                var ok = (int)response.StatusCode is >= 200 and < 500
                    && response.StatusCode != HttpStatusCode.Forbidden
                    && response.StatusCode != HttpStatusCode.UnavailableForLegalReasons;
                return (service.Name, ok);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch
            {
                return (service.Name, false);
            }
        }

        var details = (await Task.WhenAll(services.Select(Probe))).ToList();
        var total = details.Count;
        var passed = details.Count(d => d.Ok);
        if (total == 0)
        {
            return new SanctionProbeResult(false, 0, 0, []);
        }

        // Strict services (the most reliable sanctions indicators) must pass and
        // the overall pass ratio has to clear two thirds before the exit counts
        // as sanction-free. A single generic success is not enough.
        var strictNames = new HashSet<string>(services.Where(s => s.Strict).Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        var strictFailed = details.Any(d => !d.Ok && strictNames.Contains(d.Name));
        var accessible = !strictFailed && passed * 3 >= total * 2;
        return new SanctionProbeResult(accessible, passed, total, details);
    }

    /// <summary>
    /// Runs ping and IP checks.
    /// </summary>
    public static async Task<string> RunAvailabilityCheck()
    {
        var result = await RunAvailabilityCheckDetailed();
        return string.Format(ResUI.TestMeOutput, result.Delay, result.Location?.ToString() ?? Global.None);
    }

    public static Task<(int Delay, IpInfoResult? Location)> RunAvailabilityCheckDetailed() =>
        RunAvailabilityCheckDetailed(ConnectionHealthTrigger.Manual);

    internal static Task<(int Delay, IpInfoResult? Location)> RunAvailabilityCheckDetailed(ConnectionHealthTrigger trigger)
    {
        if (trigger != ConnectionHealthTrigger.AutoCheck)
            return RunAvailabilityCheckCoreAsync(trigger, CancellationToken.None);

        var core = CoreManager.Instance;
        if (!IsRunningForAutomaticHistory(core)) return Task.FromResult<(int, IpInfoResult?)>((AutomaticSkippedDelay, null));
        if (core.ReadAutomaticCheckLease() is not { } lease)
            return Task.FromResult<(int, IpInfoResult?)>((AutomaticSkippedDelay, null));
        var session = lease.Session;
        bool CanCheck() => CanMeasureAutomaticRoute(core, session) && core.IsCurrentAutomaticCheckLease(lease);
        if (!CanCheck()) return Task.FromResult<(int, IpInfoResult?)>((AutomaticSkippedDelay, null));
        return DesktopModuleManager.Instance.RunAutomaticCheckAsync<(int Delay, IpInfoResult? Location)>(
            session, true, token => RunAvailabilityCheckCoreAsync(trigger, token, CanCheck),
            result => result.Delay, (AutomaticSkippedDelay, null), cancellationToken: lease.Token, currentConsent: CanCheck,
            includeResultInHistory: result => result.Delay != AutomaticSkippedDelay);
    }

    private static bool CanMeasureAutomaticRoute(CoreManager core, long session) =>
        core.SessionId == session && AppManager.Instance.Config.GuiItem.ReadModulePreferences().Values.RouteCheck &&
        IsRunningForAutomaticHistory(core) && core.SessionId == session;

    private static async Task<(int Delay, IpInfoResult? Location)> RunAvailabilityCheckCoreAsync(
        ConnectionHealthTrigger trigger, CancellationToken cancellationToken, Func<bool>? automaticScope = null)
    {
        var core = CoreManager.Instance;
        if (!core.IsRunning)
        {
            ConnectionHealthDiagnostics.Record(trigger, ConnectionHealthStage.Availability, ConnectionHealthRoute.Inactive,
                ConnectionHealthOutcome.NotConnected, 0);
            return (-1, null);
        }

        var session = core.SessionId;
        if (automaticScope?.Invoke() == false) return (AutomaticSkippedDelay, null);
        cancellationToken.ThrowIfCancellationRequested();
        var attempt = AutomaticChecks.Begin(trigger, true, session);
        var route = ConnectionHealthDiagnostics.ClassifyRoute(core.ActiveFoxAccountId is not null, core.ActiveFoxEntryRoute);
        var started = Stopwatch.GetTimestamp();
        var outcome = ConnectionHealthOutcome.Error;
        var skippedBeforeRequest = false;
        try
        {
            var webProxy = await GetWebProxy();
            if (automaticScope?.Invoke() == false)
            {
                outcome = ConnectionHealthOutcome.SessionChanged;
                return (AutomaticSkippedDelay, null);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var ping = ConnectionHealthDiagnostics.ObserveAsync(trigger, ConnectionHealthStage.ProxiedHttp, route,
                () => trigger == ConnectionHealthTrigger.AutoCheck
                    ? MeasureAutomaticDelayAsync(webProxy, cancellationToken)
                    : GetRealPingTime(webProxy, cancellationToken), delay => delay > 0);
            var location = ConnectionHealthDiagnostics.ObserveAsync(trigger, ConnectionHealthStage.ExitLookup, route,
                    () => GetIPInfo(webProxy, cancellationToken), info => info is not null);
            await Task.WhenAll(ping, location);
            if (session != core.SessionId || !core.IsRunning || automaticScope?.Invoke() == false)
            {
                outcome = ConnectionHealthOutcome.SessionChanged;
                return (-1, null);
            }
            var results = (Delay: await ping, Location: await location);
            skippedBeforeRequest = results.Delay == AutomaticSkippedDelay;
            outcome = results.Delay > 0 ? ConnectionHealthOutcome.Passed : ConnectionHealthOutcome.NoResult;
            return results;
        }
        catch (OperationCanceledException)
        {
            outcome = ConnectionHealthOutcome.Cancelled;
            throw;
        }
        finally
        {
            if (!skippedBeforeRequest && attempt.HasValue && automaticScope?.Invoke() == true)
                AutomaticChecks.Complete(attempt, IsRunningForAutomaticHistory(core), core.SessionId, outcome);
            ConnectionHealthDiagnostics.Record(trigger, ConnectionHealthStage.Availability, route, outcome,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    internal static bool IsSafeAutomaticTestUrl(string candidate) =>
        Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" &&
        string.IsNullOrEmpty(uri.UserInfo) && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);

    private static Task<int> MeasureAutomaticDelayAsync(IWebProxy? webProxy, CancellationToken token)
    {
        var url = AppManager.Instance.Config.SpeedTestItem.SpeedPingTestUrl;
        if (string.IsNullOrWhiteSpace(url)) url = Global.SpeedPingTestUrls.FirstOrDefault() ?? "";
        // One explicit, already configured endpoint; no parallel IP service or unsolicited fallback targets.
        if (webProxy is null || !IsSafeAutomaticTestUrl(url) || webProxy.IsBypassed(new Uri(url)))
            return Task.FromResult(AutomaticSkippedDelay);
        return ProxyHealthProbe.MeasureAsync(url, webProxy, TimeSpan.FromSeconds(ModuleCatalogData514.HealthTimeoutSeconds), token, 1);
    }

    /// <summary>
    /// Gets IP information using the default local proxy.
    /// </summary>
    private static async Task<string?> GetIPInfo()
    {
        var webProxy = await GetWebProxy();

        var ipInfo = await GetIPInfo(webProxy);
        return ipInfo?.ToString() ?? Global.None;
    }

    /// <summary>
    /// Measures real ping time using configured test URL.
    /// </summary>
    private static async Task<int> GetRealPingTimeInfo()
    {
        var responseTime = -1;
        try
        {
            var webProxy = await GetWebProxy();

            for (var i = 0; i < 2; i++)
            {
                responseTime = await GetRealPingTime(webProxy);
                if (responseTime > 0)
                {
                    break;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            return -1;
        }
        return responseTime;
    }

    /// <summary>
    /// Creates local SOCKS proxy instance.
    /// </summary>
    private static async Task<WebProxy?> GetWebProxy()
    {
        return CreateActiveProxy();
    }

    public static WebProxy CreateActiveProxy()
    {
        var port = AppManager.Instance.GetLocalPort(EInboundProtocol.socks);
        var proxy = new WebProxy($"socks5://{Global.Loopback}:{port}");
        var inbound = AppManager.Instance.Config.Inbound.FirstOrDefault(x => x.Protocol == nameof(EInboundProtocol.socks));
        if (!string.IsNullOrEmpty(inbound?.User) && !string.IsNullOrEmpty(inbound.Pass))
            proxy.Credentials = new NetworkCredential(inbound.User, inbound.Pass);
        return proxy;
    }

    /// <summary>
    /// Measures response time by sending HTTP requests through proxy.
    /// </summary>
    public static async Task<int> GetRealPingTime(IWebProxy? webProxy, CancellationToken cancellationToken = default)
    {
        return await ProxyHealthProbe.MeasureAnyAsync(ProxyHealthProbe.TargetsFor(AppManager.Instance.Config.SpeedTestItem.SpeedPingTestUrl), webProxy, TimeSpan.FromSeconds(12), cancellationToken);
    }

    /// <summary>
    /// Gets IP and country information through specified proxy.
    /// </summary>
    public static async Task<IpInfoResult?> GetIPInfo(IWebProxy? webProxy, CancellationToken cancellationToken = default)
    {
        if (webProxy is null) return null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(12));
        var urls = Global.IPAPIUrls.Prepend(AppManager.Instance.Config.SpeedTestItem.IPAPIUrl)
            .Where(url => !string.IsNullOrWhiteSpace(url)).Distinct();
        var tasks = urls.Select(async url => {
            try {
                using var handler = new SocketsHttpHandler { Proxy = webProxy, UseProxy = true, AllowAutoRedirect = false };
                var policy = CertPemManager.Instance.BuildCertificateChainPolicy();
                if (policy is not null) handler.SslOptions.CertificateChainPolicy = policy;
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 65536 };
                client.DefaultRequestHeaders.UserAgent.TryParseAdd(Utils.GetVersion(false));
                client.DefaultRequestHeaders.Accept.TryParseAdd("application/json");
                var text = await client.GetStringAsync(url, stop.Token);
                return ParseIPInfo(text);
            } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch { return null; }
        }).ToList();
        try {
            while (tasks.Count > 0) {
                var completed = await Task.WhenAny(tasks); tasks.Remove(completed);
                var result = await completed;
                if (result is not null) { stop.Cancel(); return result; }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        } finally {
            stop.Cancel();
            try { await Task.WhenAll(tasks); } catch (OperationCanceledException) { }
        }
    }

    public static IpInfoResult? ParseIPInfo(string text)
    {
        try {
            var info = JsonUtils.Deserialize<IPAPIInfo>(text);
            if (info is null) return null;
            var ip = new[] { info.ip, info.clientIp, info.ip_addr, info.query }.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
            if (!IPAddress.TryParse(ip, out var address) || IPAddress.IsLoopback(address)
                || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
                || (address.AddressFamily == AddressFamily.InterNetwork && address.GetAddressBytes()[0] is 10 or 127)
                || ip!.StartsWith("198.18.") || ip.StartsWith("198.19.")) return null;
            var country = new[] { info.country_code, info.countryCode, info.location?.country_code, info.country }
                .FirstOrDefault(x => x?.Length == 2 && x.All(char.IsAsciiLetter));
            return country is null ? null : new IpInfoResult(country.ToUpperInvariant(), ip);
        } catch { return null; }
    }
}
