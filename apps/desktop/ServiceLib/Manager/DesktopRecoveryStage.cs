using ServiceLib.Handler.Builder;

namespace ServiceLib.Manager;

internal enum DesktopRecoveryStageKind
{
    Prepared,
    Stale,
    Unsupported,
    MissingProfile,
    NoUniqueActiveRouting,
    ConfigurationChanged,
    Unavailable,
    Cancelled,
}

// Even Prepared is not a launch permit. The commit path must prove the
// current receipt/selection/configuration again under its mutation fence.
internal readonly record struct DesktopRecoveryStageResult(
    DesktopRecoveryStageKind Kind, CoreConfigContext? Candidate = null);

internal static class DesktopRecoveryStage
{
    private const int MaxRoutingText = 256 * 1024;

    internal static async Task<DesktopRecoveryStageResult> PrepareAsync(
        DesktopPreparedPrimaryConfig? proof, Func<Config> liveConfig, Func<bool> ownsReceipt,
        Func<SQLiteHelper> readStore, CancellationToken cancellation = default)
    {
        if (proof is null || proof.Core != ECoreType.Xray) return new(DesktopRecoveryStageKind.Unsupported);
        using var quiet = Logging.BeginQuietPreparation();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var live = liveConfig();
            bool IsCurrent() => ownsReceipt() && proof.IsCurrent(liveConfig());
            if (!ReferenceEquals(live, liveConfig()) || !IsCurrent()) return new(DesktopRecoveryStageKind.Stale);

            var snapshot = JsonUtils.DeepCopy(live);
            var inbound = snapshot.Inbound?.FirstOrDefault(item => item.Protocol == nameof(EInboundProtocol.socks));
            if (inbound is null || proof.RequestedPort is < 1 or > 65535 ||
                proof.EffectivePort is < 1 or > 65535 || inbound.LocalPort != proof.RequestedPort)
                return new(DesktopRecoveryStageKind.ConfigurationChanged);

            var moduleValues = snapshot.GuiItem.ReadModulePreferences().Values;
            // Rendering enabled module rules publishes health observations.
            // Keep this first staging path strictly isolated instead.
            if (snapshot.TunModeItem.EnableTun || snapshot.CoreBasicItem.LogEnabled ||
                snapshot.CoreBasicItem.BindInterface.IsNotEmpty() || snapshot.CoreBasicItem.SendThrough.IsNotEmpty() ||
                snapshot.SimpleDNSItem.UseSystemHosts == true || moduleValues.Advertising ||
                moduleValues.Tracking || moduleValues.Udp443)
                return new(DesktopRecoveryStageKind.Unsupported);

            var store = readStore();
            var expectedId = proof.Selection.IndexId;
            var node = await store.TableAsync<ProfileItem>()
                .FirstOrDefaultAsync(item => item.IndexId == expectedId);
            cancellation.ThrowIfCancellationRequested();
            if (!IsCurrent()) return new(DesktopRecoveryStageKind.Stale);
            if (node is null || !string.Equals(node.IndexId, proof.Selection.IndexId, StringComparison.Ordinal))
                return new(DesktopRecoveryStageKind.MissingProfile);

            // Do not infer the effective subscription chain or replace it
            // with a plain node. The exact matcher qualifies only ordinary profiles.
            if (node.Subid.IsNotEmpty() ||
                node.ConfigType is not (EConfigType.VLESS or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks) ||
                FoxProfiles.Read(node) is not null || snapshot.EntryHopItem.Applies(node))
                return new(DesktopRecoveryStageKind.Unsupported);

            var routes = await store.TableAsync<RoutingItem>().Where(item => item.IsActive).Take(2).ToListAsync();
            cancellation.ThrowIfCancellationRequested();
            if (!IsCurrent()) return new(DesktopRecoveryStageKind.Stale);
            if (routes.Count != 1 || routes[0] is not { IsActive: true })
                return new(DesktopRecoveryStageKind.NoUniqueActiveRouting);
            var routing = routes[0];
            if (string.IsNullOrEmpty(proof.RoutingId) || !string.Equals(routing.Id, proof.RoutingId, StringComparison.Ordinal))
                return new(DesktopRecoveryStageKind.ConfigurationChanged);

            var rules = routing.RuleSet is { Length: > 0 and <= MaxRoutingText }
                ? JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet) : null;
            if (rules is null || rules.Any(rule => rule.Enabled && !Global.OutboundTags.Contains(rule.OutboundTag)))
                return new(DesktopRecoveryStageKind.Unsupported);

            // Reuse the port that was emitted under this proof. Never probe
            // for a free port, change global state, or bind a socket here.
            inbound.LocalPort = proof.EffectivePort;
            var template = await store.TableAsync<FullConfigTemplateItem>()
                .FirstOrDefaultAsync(item => item.CoreType == ECoreType.Xray);
            var dns = await store.TableAsync<DNSItem>().FirstOrDefaultAsync(item => item.CoreType == ECoreType.Xray);
            cancellation.ThrowIfCancellationRequested();
            if (!IsCurrent()) return new(DesktopRecoveryStageKind.Stale);
            if (template is { Enabled: true } || dns is { Enabled: true })
                return new(DesktopRecoveryStageKind.Unsupported);

            var built = await CoreConfigContextBuilder.BuildRecoveryCandidate(snapshot, node, routing, template, dns);
            cancellation.ThrowIfCancellationRequested();
            if (!IsCurrent()) return new(DesktopRecoveryStageKind.Stale);
            if (!built.Success || built.Context.RunCoreType != ECoreType.Xray)
                return new(DesktopRecoveryStageKind.Unsupported);

            var candidate = built.Context with
            {
                OriginalActiveSelection = proof.Selection,
                RequestedLocalPort = proof.RequestedPort,
            };
            var matched = await proof.MatchesCandidateAsync(candidate, null, liveConfig);
            cancellation.ThrowIfCancellationRequested();
            if (!IsCurrent()) return new(DesktopRecoveryStageKind.Stale);
            return matched ? new(DesktopRecoveryStageKind.Prepared, candidate) : new(DesktopRecoveryStageKind.ConfigurationChanged);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return new(DesktopRecoveryStageKind.Cancelled);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            // Fixed reason only: never expose profile, route or renderer details.
            return new(DesktopRecoveryStageKind.Unavailable);
        }
    }
}
