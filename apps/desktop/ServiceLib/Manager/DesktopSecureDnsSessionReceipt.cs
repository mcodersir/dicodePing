namespace ServiceLib.Manager;

[Flags]
public enum DesktopEncryptedDnsFormats { None = 0, Https = 1, Tls = 2, Quic = 4, Http3 = 8 }

/// <summary>Configuration fields only. Never includes resolver names, queries, addresses, or a privacy verdict.</summary>
public readonly record struct DesktopDnsGenerationSummary(DesktopEncryptedDnsFormats Formats, bool OtherUpstreamEntries);

internal sealed class DesktopSecureDnsSessionReceipt<TOwner>(
    TOwner owner, long session, DesktopActiveSelection selection, DesktopDnsGenerationSummary summary) where TOwner : class
{
    internal long Session => session;
    internal bool IsCurrent(Config live) => selection.IsCurrent(live);

    internal static DesktopSecureDnsSessionReceipt<TOwner>? Capture(
        TOwner owner, long session, DesktopPreparedPrimaryConfig prepared, string output, string launchSource, Config live)
    {
        if (session <= 0 || !prepared.IsCurrent(live) || !string.Equals(output, launchSource, StringComparison.Ordinal) ||
            Inspect(prepared.Core, output) is not { } found)
            return null;
        return new(owner, session, prepared.Selection, found);
    }

    internal DesktopDnsGenerationSummary? Read(TOwner? currentOwner, long currentSession, bool appMarksRunning, Config live) =>
        appMarksRunning && currentSession == session && ReferenceEquals(owner, currentOwner) && IsCurrent(live)
            ? summary : null;

    internal static DesktopDnsGenerationSummary? Inspect(ECoreType core, string source)
    {
        if (core is not (ECoreType.Xray or ECoreType.sing_box) || source.Length is 0 or > 1024 * 1024)
            return null;
        try
        {
            using var doc = JsonDocument.Parse(source, new JsonDocumentOptions { MaxDepth = 48 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("dns", out var dns) ||
                dns.ValueKind != JsonValueKind.Object || !dns.TryGetProperty("servers", out var servers) ||
                servers.ValueKind != JsonValueKind.Array || servers.GetArrayLength() is 0 or > 64)
                return null;

            DesktopEncryptedDnsFormats formats = default;
            bool other = false;
            foreach (var server in servers.EnumerateArray())
            {
                var type = ReadString(server, "type");
                // Hosts/FakeDNS answer from local synthetic data; they are not upstream resolvers.
                if (core == ECoreType.sing_box && type is "hosts" or "fakeip") continue;
                var address = server.ValueKind == JsonValueKind.String ? server.GetString() : ReadString(server, "address");
                if (core == ECoreType.Xray && string.Equals(address, "fakedns", StringComparison.Ordinal)) continue;

                var format = core == ECoreType.Xray
                    ? IsXrayHttps(address) ? DesktopEncryptedDnsFormats.Https : DesktopEncryptedDnsFormats.None
                    : InspectSingBox(server, type);
                formats |= format;
                other |= format == DesktopEncryptedDnsFormats.None;
            }
            return new(formats, other);
        }
        catch (JsonException) { return null; }
    }

    private static bool IsXrayHttps(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
        uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 &&
        uri.Port is > 0 and <= 65535 && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;

    private static DesktopEncryptedDnsFormats InspectSingBox(JsonElement server, string? type)
    {
        var host = ReadString(server, "server");
        if (server.ValueKind != JsonValueKind.Object || string.IsNullOrEmpty(host) ||
            Uri.CheckHostName(host) is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            server.TryGetProperty("server_port", out var port) && (port.ValueKind != JsonValueKind.Number ||
                !port.TryGetInt32(out var number) || number is < 1 or > 65535))
            return default;

        if (server.TryGetProperty("tls", out var tls) && (tls.ValueKind != JsonValueKind.Object ||
            tls.TryGetProperty("enabled", out var enabled) && enabled.ValueKind != JsonValueKind.True ||
            tls.TryGetProperty("insecure", out var insecure) && insecure.ValueKind != JsonValueKind.False))
            return default;

        if (type is "https" or "h3" && server.TryGetProperty("path", out var path) &&
            (path.ValueKind != JsonValueKind.String || path.GetString()?.StartsWith('/') != true))
            return default;

        return type switch
        {
            "https" => DesktopEncryptedDnsFormats.Https,
            "tls" => DesktopEncryptedDnsFormats.Tls,
            "quic" => DesktopEncryptedDnsFormats.Quic,
            "h3" => DesktopEncryptedDnsFormats.Http3,
            _ => default,
        };
    }

    private static string? ReadString(JsonElement source, string key) =>
        source.ValueKind == JsonValueKind.Object && source.TryGetProperty(key, out var item) &&
        item.ValueKind == JsonValueKind.String ? item.GetString() : null;
}
