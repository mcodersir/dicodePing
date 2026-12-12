using System.Globalization;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json.Nodes;

namespace ServiceLib.Services;

public sealed record GpsSpoofingCoordinates(
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    string Label,
    string Source);

public static class DesktopGpsSpoofingService
{
    public static event Action? SpoofingUpdated;

    private static readonly Dictionary<string, (double Lat, double Lon, string City)> CountryFallbacks = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DE"] = (52.5200, 13.4050, "Berlin, DE"),
        ["GB"] = (51.5074, -0.1278, "London, GB"),
        ["US"] = (40.7128, -74.0060, "New York, US"),
        ["NL"] = (52.3676, 4.9041, "Amsterdam, NL"),
        ["FR"] = (48.8566, 2.3522, "Paris, FR"),
        ["FI"] = (60.1699, 24.9384, "Helsinki, FI"),
        ["SE"] = (59.3293, 18.0686, "Stockholm, SE"),
        ["CH"] = (47.3769, 8.5417, "Zurich, CH"),
        ["TR"] = (41.0082, 28.9784, "Istanbul, TR"),
        ["AE"] = (25.2048, 55.2708, "Dubai, AE"),
        ["CA"] = (43.6532, -79.3832, "Toronto, CA"),
        ["JP"] = (35.6762, 139.6503, "Tokyo, JP"),
        ["SG"] = (1.3521, 103.8198, "Singapore, SG"),
        ["AU"] = (-33.8688, 151.2093, "Sydney, AU"),
        ["IR"] = (35.6892, 51.3890, "Tehran, IR"),
    };

    public static GpsSpoofingCoordinates GetEffectiveCoordinates(Config config)
    {
        var gui = config.GuiItem;
        var lat = Math.Clamp(double.IsFinite(gui.GpsLatitude) ? gui.GpsLatitude : 35.6892, -90, 90);
        var lon = Math.Clamp(double.IsFinite(gui.GpsLongitude) ? gui.GpsLongitude : 51.3890, -180, 180);
        var acc = Math.Clamp(double.IsFinite(gui.GpsAccuracyMeters) && gui.GpsAccuracyMeters > 0 ? gui.GpsAccuracyMeters : 20, 1, 10000);
        var mode = string.Equals(gui.GpsSpoofingMode, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "exit-ip";
        var label = string.IsNullOrWhiteSpace(gui.GpsLocationLabel)
            ? $"{lat.ToString("0.####", CultureInfo.InvariantCulture)}, {lon.ToString("0.####", CultureInfo.InvariantCulture)}"
            : gui.GpsLocationLabel;
        return new GpsSpoofingCoordinates(lat, lon, acc, label, mode);
    }

    public static string BuildGeolocationOverrideScript(double latitude, double longitude, double accuracyMeters)
    {
        var lat = Math.Clamp(latitude, -90, 90).ToString("0.######", CultureInfo.InvariantCulture);
        var lon = Math.Clamp(longitude, -180, 180).ToString("0.######", CultureInfo.InvariantCulture);
        var acc = Math.Clamp(accuracyMeters, 1, 10000).ToString("0.##", CultureInfo.InvariantCulture);
        return $$"""
            (() => {
              "use strict";
              let lastId = 0;
              const timers = new Map();
              const buildPosition = () => Object.freeze({
                coords: Object.freeze({
                  latitude: {{lat}},
                  longitude: {{lon}},
                  accuracy: {{acc}},
                  altitude: null,
                  altitudeAccuracy: null,
                  heading: null,
                  speed: null
                }),
                timestamp: Date.now()
              });
              const overrideGeo = Object.freeze({
                getCurrentPosition(success, error) {
                  if (typeof success === "function") setTimeout(() => success(buildPosition()), 0);
                },
                watchPosition(success, error) {
                  const id = ++lastId;
                  if (typeof success === "function") {
                    const t = setTimeout(() => { timers.delete(id); success(buildPosition()); }, 0);
                    timers.set(id, t);
                  }
                  return id;
                },
                clearWatch(id) {
                  clearTimeout(timers.get(id));
                  timers.delete(id);
                }
              });
              try {
                Object.defineProperty(navigator, "geolocation", { value: overrideGeo, configurable: true });
              } catch {
                try {
                  navigator.geolocation.getCurrentPosition = overrideGeo.getCurrentPosition;
                  navigator.geolocation.watchPosition = overrideGeo.watchPosition;
                  navigator.geolocation.clearWatch = overrideGeo.clearWatch;
                } catch {}
              }
            })();
            """;
    }

    public static async Task<GpsSpoofingCoordinates?> SyncWithExitIpAsync(Config config, CancellationToken ct = default)
    {
        try
        {
            var proxy = CoreManager.Instance.IsRunning ? ConnectionHandler.CreateActiveProxy() : null;
            if (proxy is null)
                return null;

            var resolved = await ResolveExitIpCoordinatesAsync(proxy, config.SpeedTestItem.IPAPIUrl, ct).ConfigureAwait(false);
            if (resolved is null)
                return null;

            config.GuiItem.GpsLatitude = resolved.Latitude;
            config.GuiItem.GpsLongitude = resolved.Longitude;
            config.GuiItem.GpsAccuracyMeters = resolved.AccuracyMeters;
            config.GuiItem.GpsLocationLabel = resolved.Label;
            await ConfigHandler.SaveConfig(config).ConfigureAwait(false);

            if (config.GuiItem.GpsSpoofingEnabled)
                await TryApplyCdpGeolocationOverrideAsync(config, ct).ConfigureAwait(false);

            SpoofingUpdated?.Invoke();
            return resolved;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Logging.SaveLog("DesktopGpsSpoofingService.SyncWithExitIpAsync", ex);
            return null;
        }
    }

    public static async Task<GpsSpoofingCoordinates?> ResolveExitIpCoordinatesAsync(IWebProxy proxy, string? preferredUrl, CancellationToken ct = default)
    {
        var urls = new List<string>();
        if (!string.IsNullOrWhiteSpace(preferredUrl))
            urls.Add(preferredUrl);
        urls.AddRange(Global.IPAPIUrls);
        urls.Add("https://ipwho.is/");
        urls.Add("https://ipapi.co/json/");

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(12));

        foreach (var url in urls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var handler = new SocketsHttpHandler { Proxy = proxy, UseProxy = true, AllowAutoRedirect = true };
                var policy = CertPemManager.Instance.BuildCertificateChainPolicy();
                if (policy is not null)
                    handler.SslOptions.CertificateChainPolicy = policy;
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 65536 };
                client.DefaultRequestHeaders.UserAgent.TryParseAdd(Utils.GetVersion(false));
                client.DefaultRequestHeaders.Accept.TryParseAdd("application/json");
                var text = await client.GetStringAsync(url, stop.Token).ConfigureAwait(false);
                var parsed = ParseGeoCoordinates(text);
                if (parsed is not null)
                    return parsed;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }
        return null;
    }

    internal static GpsSpoofingCoordinates? ParseGeoCoordinates(string jsonText)
    {
        try
        {
            var info = JsonUtils.Deserialize<IPAPIInfo>(jsonText);
            if (info is null)
                return null;

            double? lat = info.latitude ?? info.lat ?? info.location?.latitude;
            double? lon = info.longitude ?? info.lon ?? info.location?.longitude;
            if ((lat is null || lon is null) && !string.IsNullOrWhiteSpace(info.loc))
            {
                var parts = info.loc.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length == 2 &&
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLat) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLon))
                {
                    lat = parsedLat;
                    lon = parsedLon;
                }
            }

            var country = new[] { info.country_code, info.countryCode, info.location?.country_code, info.country }
                .FirstOrDefault(x => x?.Length == 2 && x.All(char.IsAsciiLetter))?.ToUpperInvariant();
            var city = !string.IsNullOrWhiteSpace(info.city) ? info.city.Trim() : info.location?.city?.Trim();

            if (lat is { } lt && lon is { } ln && double.IsFinite(lt) && double.IsFinite(ln) && !(lt == 0 && ln == 0))
            {
                var label = !string.IsNullOrWhiteSpace(city) && !string.IsNullOrWhiteSpace(country)
                    ? $"{city}, {country}"
                    : (!string.IsNullOrWhiteSpace(city) ? city : (country ?? "Exit IP"));
                return new GpsSpoofingCoordinates(Math.Clamp(lt, -90, 90), Math.Clamp(ln, -180, 180), 25, label, "exit-ip");
            }

            if (!string.IsNullOrWhiteSpace(country) && CountryFallbacks.TryGetValue(country, out var fallback))
            {
                var label = !string.IsNullOrWhiteSpace(city) ? $"{city}, {country}" : fallback.City;
                return new GpsSpoofingCoordinates(fallback.Lat, fallback.Lon, 1500, label, "exit-ip");
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    public static async Task<int> TryApplyCdpGeolocationOverrideAsync(Config config, CancellationToken ct = default)
    {
        var applied = 0;
        var ports = GetCandidateCdpPorts();
        if (ports.Count == 0)
            return 0;

        using var http = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromMilliseconds(800),
        };
        var coords = GetEffectiveCoordinates(config);

        foreach (var port in ports)
        {
            try
            {
                var json = await http.GetStringAsync($"http://127.0.0.1:{port}/json/list", ct).ConfigureAwait(false);
                var targets = JsonNode.Parse(json)?.AsArray();
                if (targets is null) continue;

                foreach (var target in targets)
                {
                    var wsUrl = target?["webSocketDebuggerUrl"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(wsUrl)) continue;
                    if (await SendCdpGeolocationCommandAsync(wsUrl, config.GuiItem.GpsSpoofingEnabled, coords, ct).ConfigureAwait(false))
                        applied++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }
        return applied;
    }

    private static List<int> GetCandidateCdpPorts()
    {
        var ports = new List<int> { 9222, 9229 };
        var env = Environment.GetEnvironmentVariable("DICODE_CDP_PORT");
        if (int.TryParse(env, out var customPort) && customPort is >= 1024 and <= 65535 && !ports.Contains(customPort))
            ports.Insert(0, customPort);
        return ports;
    }

    private static async Task<bool> SendCdpGeolocationCommandAsync(
        string wsUrl,
        bool enabled,
        GpsSpoofingCoordinates coords,
        CancellationToken ct)
    {
        try
        {
            using var ws = new ClientWebSocket();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await ws.ConnectAsync(new Uri(wsUrl), timeout.Token).ConfigureAwait(false);

            var payload = enabled
                ? JsonSerializer.Serialize(new
                {
                    id = 1,
                    method = "Emulation.setGeolocationOverride",
                    @params = new
                    {
                        latitude = coords.Latitude,
                        longitude = coords.Longitude,
                        accuracy = coords.AccuracyMeters,
                    }
                })
                : JsonSerializer.Serialize(new
                {
                    id = 1,
                    method = "Emulation.clearGeolocationOverride",
                });

            var bytes = Encoding.UTF8.GetBytes(payload);
            await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, timeout.Token).ConfigureAwait(false);
            var buffer = new byte[1024];
            _ = await ws.ReceiveAsync(buffer, timeout.Token).ConfigureAwait(false);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void NotifyUpdated() => SpoofingUpdated?.Invoke();
}
