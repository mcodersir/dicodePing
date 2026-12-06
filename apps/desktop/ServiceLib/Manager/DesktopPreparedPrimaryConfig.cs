namespace ServiceLib.Manager;

/// <summary>Memory-only evidence about the exact generated launch text. It is
/// not authority to start a core, nor proof of child reads or usable traffic.</summary>
internal sealed class DesktopPreparedPrimaryConfig(DesktopActiveSelection selection, ECoreType core, byte[] digest)
{
    private const int MaxBytes = 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static bool IsEligible(CoreConfigContext main, CoreConfigContext? pre, Config live) =>
        main.OriginalActiveSelection is { } selected && selected.IsCurrent(live) &&
        IsOrdinary(main, pre, selected.IndexId);

    private static bool IsOrdinary(CoreConfigContext main, CoreConfigContext? pre, string selected)
    {
        var node = main.Node;
        return pre is null && !string.IsNullOrWhiteSpace(selected) && !main.IsTunEnabled &&
            !main.AppConfig.TunModeItem.EnableTun && !main.UseEntryHop && !main.AppConfig.EntryHopItem.Applies(node) &&
            main.FullConfigTemplate is not { Enabled: true } && main.CustomOutboundContent.Count == 0 &&
            main.CustomOutboundMap.Count == 0 &&
            !main.AllProxiesMap.Values.Any(other => !ReferenceEquals(other, node)) &&
            main.RunCoreType is ECoreType.Xray or ECoreType.sing_box &&
            node.ConfigType is EConfigType.VLESS or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks &&
            FoxProfiles.Read(node) is null &&
            string.Equals(node.IndexId, selected, StringComparison.Ordinal) &&
            string.Equals(main.AppConfig.IndexId, selected, StringComparison.Ordinal);
    }

    // Only the existing successful launch write is supplied; this does no I/O.
    internal static DesktopPreparedPrimaryConfig? Capture(CoreConfigContext main, ECoreType? launchedCore,
        string? emittedText, Config live)
    {
        if (emittedText is null || launchedCore != main.RunCoreType ||
            main.OriginalActiveSelection is not { } selected || !IsEligible(main, null, live) ||
            TryDigest(emittedText) is not { } hash || !selected.IsCurrent(live))
            return null;
        return new(selected, main.RunCoreType, hash)
        {
            RequestedPort = main.RequestedLocalPort,
            RoutingId = main.RoutingItem?.Id,
            EffectivePort = main.AppConfig.Inbound.FirstOrDefault(item =>
                item.Protocol == nameof(EInboundProtocol.socks))?.LocalPort ?? 0,
        };
    }

    internal DesktopActiveSelection Selection => selection;
    internal ECoreType Core => core;
    internal int RequestedPort { get; private init; }
    internal string? RoutingId { get; private init; }
    internal int EffectivePort { get; private init; }

    internal bool IsCurrent(Config live) => selection.IsCurrent(live);

    internal async Task<bool> MatchesCandidateAsync(CoreConfigContext candidate, CoreConfigContext? pre, Func<Config> getLive)
    {
        var live = getLive();
        if (!IsCurrent(live) || candidate.RunCoreType != core || !IsEligible(candidate, pre, live)) return false;
        var rendered = await CoreConfigHandler.GenerateClientConfig(candidate, fileName: null);
        if (!rendered.Success || rendered.Data is not string source || source.Length > MaxBytes) return false;
        try
        {
            var text = core == ECoreType.sing_box ? PrepareSingBoxLaunchText(source) : source;
            return text is not null && TryDigest(text) is { } hash &&
                CryptographicOperations.FixedTimeEquals(digest, hash) && IsCurrent(getLive());
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    internal static string? PrepareSingBoxLaunchText(string source)
    {
        if (JsonNode.Parse(source) is not JsonObject root) return null;
        var log = root["log"] as JsonObject ?? new JsonObject();
        log["level"] = "info"; log["disabled"] = false; log.Remove("output"); root["log"] = log;
        return root.ToJsonString();
    }

    private static byte[]? TryDigest(string text)
    {
        if (text.Length is <= 0 or > MaxBytes) return null;
        try
        {
            if (StrictUtf8.GetByteCount(text) > MaxBytes) return null;
            var bytes = StrictUtf8.GetBytes(text);
            try { return SHA256.HashData(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (EncoderFallbackException) { return null; }
    }
}
