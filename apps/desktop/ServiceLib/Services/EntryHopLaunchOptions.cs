namespace ServiceLib.Services;

// Only user-selected options belong to the helper's launch identity. Mutable
// health/scan results are runtime metadata and must not invalidate reuse.
internal sealed record EntryHopLaunchOptions(
    bool Enabled, string? Kind, string? ProfileId, string? SubscriptionId,
    string? Policy, int Port, string ChainRole, int RescanAfterFailures,
    string? Transport, string? ScanMode, string? Obfuscation, string? Noise,
    string? HandshakeVia, string? Nat64, string? Opener, bool VerifyTls,
    string? Psiphon, string? Sni, string? Ipv6)
{
    internal static EntryHopLaunchOptions Capture(EntryHopItem item) => new(
        item.Enabled, item.Kind, item.ProfileId, item.SubscriptionId,
        item.Policy, item.Port, item.NormalizedChainRole, item.RescanAfterFailures,
        item.TransportPreference, item.ScanMode, item.ObfuscationMode, item.NoizeProfile,
        item.HandshakeVia, item.Nat64Spec, item.OpenerMode, item.EnableTlsVerify,
        item.PsiphonMode, item.MasqueSni, item.Ipv6Mode);

    internal static string ConnectionKey(EntryHopItem item, string network, string? viaOverride)
    {
        var effectiveVia = !string.IsNullOrWhiteSpace(viaOverride) ? viaOverride.Trim() : item.HandshakeVia?.Trim() ?? "";
        var text = JsonSerializer.Serialize(new { Options = Capture(item), EffectiveVia = effectiveVia, Network = network });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    internal static async Task<bool> PersistRuntimeOutcomeAsync(
        Config runtime, EntryHopLaunchOptions requested, Config? live, Func<Config, Task<int>> save)
    {
        if (live is null) return false;
        var current = Capture(live.EntryHopItem);
        var outcome = runtime.EntryHopItem;

        // A later user edit invalidates this outcome. A matching auto-rebound
        // port is permitted, but never overwrite an unrelated newly chosen port.
        if (current != requested && current != requested with { Port = outcome.Port })
            return false;

        // BuildAll uses a deep clone. Persisting that clone would restore old
        // unrelated settings (including profile selection) after a long scan.
        // Transfer only the successful/probe metadata to the still-live config.
        live.EntryHopItem.Port = outcome.Port;
        live.EntryHopItem.LastTransport = outcome.LastTransport;
        live.EntryHopItem.NetworkKey = outcome.NetworkKey;
        live.EntryHopItem.ConsecutiveFailures = outcome.ConsecutiveFailures;
        return await save(live) == 0;
    }
}
