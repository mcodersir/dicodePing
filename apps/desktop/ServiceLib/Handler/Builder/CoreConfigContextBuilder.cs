using System.ComponentModel.DataAnnotations;

namespace ServiceLib.Handler.Builder;

public record CoreConfigContextBuilderResult(CoreConfigContext Context, NodeValidatorResult ValidatorResult)
{
    public bool Success => ValidatorResult.Success;
}

/// <summary>
///     Holds the results of a full context build, including the main context and an optional
///     pre-socks context (e.g. for TUN protection or pre-socks chaining).
/// </summary>
public record CoreConfigContextBuilderAllResult(
    CoreConfigContextBuilderResult MainResult,
    CoreConfigContextBuilderResult? PreSocksResult)
{
    /// <summary>True only when both the main result and (if present) the pre-socks result succeeded.</summary>
    public bool Success => MainResult.Success && (PreSocksResult?.Success ?? true);

    /// <summary>
    ///     Merges all errors and warnings from the main result and the optional pre-socks result
    ///     into a single <see cref="NodeValidatorResult" /> for unified notification.
    /// </summary>
    public NodeValidatorResult CombinedValidatorResult => new(
        [.. MainResult.ValidatorResult.Errors, .. PreSocksResult?.ValidatorResult.Errors ?? []],
        [.. MainResult.ValidatorResult.Warnings, .. PreSocksResult?.ValidatorResult.Warnings ?? []]);
}

public class CoreConfigContextBuilder
{
    /// <summary>
    ///     Builds a <see cref="CoreConfigContext" /> for the given node, resolves its proxy map,
    ///     and processes outbound nodes referenced by routing rules.
    /// </summary>
    public static Task<CoreConfigContextBuilderResult> Build(Config config, ProfileItem node) =>
        BuildImpl(config, node, null);

    // Non-null only after recovery has captured one explicit ordinary route.
    // Avoid fallback writes or virtual subscription chain resolution here.
    internal static Task<CoreConfigContextBuilderResult> BuildRecoveryCandidate(
        Config snapshot, ProfileItem node, RoutingItem explicitRouting, FullConfigTemplateItem? template, DNSItem? dns) =>
        BuildImpl(snapshot, node, new RecoveryRows(explicitRouting, template, dns));

    private sealed record RecoveryRows(RoutingItem Routing, FullConfigTemplateItem? Template, DNSItem? Dns);

    private static async Task<CoreConfigContextBuilderResult> BuildImpl(
        Config config, ProfileItem node, RecoveryRows? recovery)
    {
        var staging = recovery is not null;
        config = JsonUtils.DeepCopy(config);
        if (Utils.IsWindows() && config.TunModeItem.EnableTun && config.CoreBasicItem.BindInterface.IsNullOrEmpty())
            config.CoreBasicItem.BindInterface = PhysicalUplink.Find();
        if (config.EntryHopItem.Enabled && config.EntryHopItem.Kind != "external")
        {
            var allocatedPort = EntryHopService.ResolveAvailablePort(config.EntryHopItem, preserveActive: true);
            if (allocatedPort != AppManager.Instance.Config.EntryHopItem.Port)
                AppManager.Instance.Config.EntryHopItem.Port = allocatedPort;
        }
        if (config.EntryHopItem.Enabled &&
            (config.EntryHopItem.NormalizedChainRole == "standalone"
             || EntryHopConfiguration.IsStandaloneNode(node)
             || node is null
             || (node.IndexId.IsNullOrEmpty() && node.Address.IsNullOrEmpty() && !node.ConfigType.IsComplexType())))
        {
            node = EntryHopItem.CreateStandaloneProfile(config.EntryHopItem);
        }
        if (!staging && !EntryHopConfiguration.IsStandaloneNode(node)) node = FoxProfiles.ForConnection(await FoxProfiles.ResolveLocalAsync(node));
        if (FoxProfiles.Read(node) is not null) config.TunModeItem.Mtu = Math.Min(config.TunModeItem.Mtu > 0 ? config.TunModeItem.Mtu : 1400, 1400);
        var runCoreType = AppManager.Instance.GetCoreType(node, node.ConfigType);
        var coreType = runCoreType == ECoreType.sing_box ? ECoreType.sing_box : ECoreType.Xray;
        var useEntryHop = (FoxProfiles.Read(node) is null || config.EntryHopItem.NormalizedChainRole == "exit")
                          && node.ConfigType != EConfigType.Custom
                          && config.EntryHopItem.Applies(node);
        var exitUpstreamPort = useEntryHop
                               && config.EntryHopItem.NormalizedChainRole == "exit"
                               && string.IsNullOrWhiteSpace(config.EntryHopItem.HandshakeVia)
            ? Utils.GetFreePort(config.EntryHopItem.Port is >= 1024 and < 65535 ? config.EntryHopItem.Port + 1 : 61081)
            : 0;
        var context = new CoreConfigContext
        {
            Node = node,
            UseEntryHop = useEntryHop,
            ExitUpstreamPort = exitUpstreamPort,
            RunCoreType = runCoreType,
            AllProxiesMap = [],
            AppConfig = config,
            FullConfigTemplate = recovery is null ? await AppManager.Instance.GetFullConfigTemplateItem(coreType) : recovery.Template,
            IsTunEnabled = config.TunModeItem.EnableTun,
            SimpleDnsItem = config.SimpleDNSItem,
            ProtectDomainList = [],
            RawDnsItem = recovery is null ? await AppManager.Instance.GetDNSItem(coreType) : recovery.Dns,
            RoutingItem = recovery?.Routing ?? await ConfigHandler.GetDefaultRouting(config),
            IsWindows = Utils.IsWindows(),
            IsMacOS = Utils.IsMacOS(),
            IsLinux = Utils.IsLinux(),
            HasGlobalIPv6Address = Utils.HasGlobalIPv6Address(),
            ProtectCoreTypeList = config.TunModeItem.EnableTun ? [ECoreType.Xray, ECoreType.sing_box] : []
        };
        var validatorResult = NodeValidatorResult.Empty();
        // The staging caller has already ruled out non-built-in outbound
        // tags and a subscription chain. Never synthesize one during staging.
        var (actNode, nodeValidatorResult) = await ResolveNodeAsync(context, node, includeSubChain: !staging);
        if (!nodeValidatorResult.Success)
        {
            return new CoreConfigContextBuilderResult(context, nodeValidatorResult);
        }
        context = context with { Node = actNode };
        validatorResult.Warnings.AddRange(nodeValidatorResult.Warnings);
        if (!(context.RoutingItem?.RuleSet.IsNullOrEmpty() ?? true))
        {
            var rules = JsonUtils.Deserialize<List<RulesItem>>(context.RoutingItem?.RuleSet) ?? [];
            foreach (var ruleItem in rules.Where(ruleItem =>
                         ruleItem.Enabled && !Global.OutboundTags.Contains(ruleItem.OutboundTag)))
            {
                if (ruleItem.OutboundTag.IsNullOrEmpty())
                {
                    validatorResult.Warnings.Add(string.Format(ResUI.MsgRoutingRuleEmptyOutboundTag, ruleItem.Remarks));
                    ruleItem.OutboundTag = Global.ProxyTag;
                    continue;
                }
                var ruleOutboundNode = await AppManager.Instance.GetProfileItemViaRemarks(ruleItem.OutboundTag);
                if (ruleOutboundNode == null)
                {
                    validatorResult.Warnings.Add(string.Format(ResUI.MsgRoutingRuleOutboundNodeNotFound,
                        ruleItem.Remarks, ruleItem.OutboundTag));
                    ruleItem.OutboundTag = Global.ProxyTag;
                    continue;
                }

                var (actRuleNode, ruleNodeValidatorResult) = await ResolveNodeAsync(context, ruleOutboundNode, false);
                validatorResult.Warnings.AddRange(ruleNodeValidatorResult.Warnings.Select(w =>
                    string.Format(ResUI.MsgRoutingRuleOutboundNodeWarning, ruleItem.Remarks, ruleItem.OutboundTag, w)));
                if (!ruleNodeValidatorResult.Success)
                {
                    validatorResult.Warnings.AddRange(ruleNodeValidatorResult.Errors.Select(e =>
                        string.Format(ResUI.MsgRoutingRuleOutboundNodeError, ruleItem.Remarks, ruleItem.OutboundTag,
                            e)));
                    ruleItem.OutboundTag = Global.ProxyTag;
                    continue;
                }

                context.AllProxiesMap[$"remark:{ruleItem.OutboundTag}"] = actRuleNode;
            }
        }

        if (context.IsTunEnabled && context.AppConfig.TunModeItem.RouteExcludeAddress is { Count: > 0 })
        {
            var appConfig = JsonUtils.DeepCopy(config);
            var routeExcludeAddressList = new List<string>();
            foreach (var addr in context.AppConfig.TunModeItem.RouteExcludeAddress)
            {
                try
                {
                    // PattN: both cores get a prefix, without spaces: an address alone stands for itself, not for the
                    // network of its class IPNetwork2 guesses (all of 188.144.0.0/16 for 188.144.99.0), and sing-box
                    // refuses an address without a prefix length, or with a space
                    routeExcludeAddressList.Add(IPNetwork2.Parse(addr.Trim(), CidrGuess.ClassLess).ToString());
                }
                catch
                {
                    validatorResult.Warnings.Add(string.Format(ResUI.MsgTunRouteExcludeInvalidAddress, addr));
                }
            }
            appConfig.TunModeItem.RouteExcludeAddress = routeExcludeAddressList;
            context = context with { AppConfig = appConfig };
        }
        if (!context.AppConfig.CoreBasicItem.SendThrough.IsNullOrEmpty()
            && !Utils.IsLocalIP(context.AppConfig.CoreBasicItem.SendThrough))
        {
            validatorResult.Warnings.Add(string.Format(ResUI.MsgInvalidProperty, ResUI.TbSettingsSendThrough));
            var appConfig = JsonUtils.DeepCopy(config);
            appConfig.CoreBasicItem.SendThrough = string.Empty;
            context = context with { AppConfig = appConfig };
        }
        if (!context.AppConfig.CoreBasicItem.BindInterface.IsNullOrEmpty()
            && (!Utils.ContainsInterfaceName(context.AppConfig.CoreBasicItem.BindInterface)
            || !(context.IsTunEnabled || context.IsWindows)))
        {
            validatorResult.Warnings.Add(string.Format(ResUI.MsgInvalidProperty, ResUI.TbSettingsBindInterface));
            var appConfig = JsonUtils.DeepCopy(config);
            appConfig.CoreBasicItem.BindInterface = string.Empty;
            context = context with { AppConfig = appConfig };
        }

        return new CoreConfigContextBuilderResult(context, validatorResult);
    }

    /// <summary>
    ///     Builds the main <see cref="CoreConfigContext" /> for <paramref name="node" /> and, when
    ///     the main build succeeds, also builds the optional pre-socks context required for TUN
    ///     protection or pre-socks proxy chaining.
    /// </summary>
    public static async Task<CoreConfigContextBuilderAllResult> BuildAll(Config config, ProfileItem node)
    {
        var selection = config.ReadActiveSelection();
        var suppliedId = node.IndexId;
        config = JsonUtils.DeepCopy(config);
        var inbound = config.Inbound.First(i => i.Protocol == nameof(EInboundProtocol.socks));
        var requestedPort = inbound.LocalPort;
        var runtime = CoreManager.Instance;
        inbound.LocalPort = runtime.IsRunning && runtime.RequestedLocalPort == requestedPort
            ? runtime.ActiveLocalPort : Utils.GetFreePort(requestedPort);
        var mainResult = await Build(config, node);
        mainResult = mainResult with { Context = mainResult.Context with
        {
            RequestedLocalPort = requestedPort,
            OriginalActiveSelection = !string.IsNullOrEmpty(suppliedId)
                && string.Equals(selection.IndexId, suppliedId, StringComparison.Ordinal) ? selection : null,
        } };
        if (!mainResult.Success)
        {
            return new CoreConfigContextBuilderAllResult(mainResult, null);
        }

        var preResult = await BuildPreSocksIfNeeded(mainResult.Context);
        if (preResult is null)
        {
            return new CoreConfigContextBuilderAllResult(mainResult, null);
        }

        var resolvedMainResult = mainResult with
        {
            Context = mainResult.Context with
            {
                IsTunEnabled = false,
                // main core doesn't handle tun directly when pre-socks is used
                ProtectDomainList = [.. mainResult.Context.ProtectDomainList, .. preResult.Context.ProtectDomainList],
            },
        };
        if (mainResult.Context.IsTunEnabled
            && mainResult.Context.AppConfig.TunModeItem.StrictRoute)
        {
            var appConfig = JsonUtils.DeepCopy(mainResult.Context.AppConfig);
            // The bridge protects the core process. Match the reference strict-route path;
            // binding it again can conflict with Windows interface selection.
            appConfig.CoreBasicItem.BindInterface = string.Empty;
            appConfig.CoreBasicItem.SendThrough = string.Empty;
            resolvedMainResult = resolvedMainResult with
            {
                Context = resolvedMainResult.Context with
                {
                    AppConfig = appConfig,
                },
            };
        }
        return new CoreConfigContextBuilderAllResult(resolvedMainResult, preResult);
    }

    /// <summary>
    ///     Determines whether a pre-socks context is required for <paramref name="nodeContext" />
    ///     and, if so, builds and returns it. Returns <c>null</c> when no pre-socks core is needed.
    /// </summary>
    private static async Task<CoreConfigContextBuilderResult?> BuildPreSocksIfNeeded(CoreConfigContext nodeContext)
    {
        var config = nodeContext.AppConfig;
        var node = nodeContext.Node;
        var coreType = AppManager.Instance.GetCoreType(node, node.ConfigType);

        var preSocksItem = ConfigHandler.GetPreSocksItem(config, node, coreType);
        if (preSocksItem != null)
        {
            var preSocksResult = await Build(nodeContext.AppConfig, preSocksItem);

            var protectCoreTypeList = new HashSet<ECoreType>(nodeContext.ProtectCoreTypeList) { nodeContext.RunCoreType };

            return preSocksResult with
            {
                Context = preSocksResult.Context with
                {
                    ProtectDomainList =
                    [.. nodeContext.ProtectDomainList ?? [], .. preSocksResult.Context.ProtectDomainList ?? []],
                    ProtectCoreTypeList = protectCoreTypeList,
                    UseEntryHop = false,
                },
            };
        }

        return null;
    }

    /// <summary>
    ///     Resolves a node into the context, optionally wrapping it in a subscription-level proxy chain.
    ///     Returns the effective (possibly replaced) node and the validation result.
    /// </summary>
    public static async Task<(ProfileItem, NodeValidatorResult)> ResolveNodeAsync(CoreConfigContext context,
        ProfileItem node,
        bool includeSubChain = true)
    {
        if (node.IndexId.IsNullOrEmpty())
        {
            return (node, NodeValidatorResult.Empty());
        }

        if (includeSubChain)
        {
            var (virtualChainNode, chainValidatorResult) = await BuildSubscriptionChainNodeAsync(node);
            if (virtualChainNode != null)
            {
                context.AllProxiesMap[virtualChainNode.IndexId] = virtualChainNode;
                var (resolvedNode, resolvedResult) = await ResolveNodeAsync(context, virtualChainNode, false);
                resolvedResult.Warnings.InsertRange(0, chainValidatorResult.Warnings);
                return (resolvedNode, resolvedResult);
            }
            // Chain not built but warnings may still exist (e.g. missing profiles)
            if (chainValidatorResult.Warnings.Count > 0)
            {
                var fillResult = await RegisterNodeAsync(context, node);
                fillResult.Warnings.InsertRange(0, chainValidatorResult.Warnings);
                return (node, fillResult);
            }
        }

        var registerResult = await RegisterNodeAsync(context, node);
        return (node, registerResult);
    }

    /// <summary>
    ///     If the node's subscription defines prev/next profiles, creates a virtual
    ///     <see cref="EConfigType.ProxyChain" /> node that wraps them together.
    ///     Returns <c>null</c> as the chain item when no chain is needed.
    ///     Any warnings (e.g. missing prev/next profile) are returned in the validator result.
    /// </summary>
    private static async Task<(ProfileItem? ChainNode, NodeValidatorResult ValidatorResult)>
        BuildSubscriptionChainNodeAsync(ProfileItem node)
    {
        var result = NodeValidatorResult.Empty();

        if (node.Subid.IsNullOrEmpty() || node.ConfigType == EConfigType.Custom)
        {
            return (null, result);
        }

        var subItem = await AppManager.Instance.GetSubItem(node.Subid);
        if (subItem == null)
        {
            return (null, result);
        }

        ProfileItem? prevNode = null;
        ProfileItem? nextNode = null;

        if (!subItem.PrevProfile.IsNullOrEmpty())
        {
            prevNode = await AppManager.Instance.GetProfileItemViaRemarks(subItem.PrevProfile);
            if (prevNode == null)
            {
                result.Warnings.Add(string.Format(ResUI.MsgSubscriptionPrevProfileNotFound, subItem.PrevProfile));
            }
        }
        if (!subItem.NextProfile.IsNullOrEmpty())
        {
            nextNode = await AppManager.Instance.GetProfileItemViaRemarks(subItem.NextProfile);
            if (nextNode == null)
            {
                result.Warnings.Add(string.Format(ResUI.MsgSubscriptionNextProfileNotFound, subItem.NextProfile));
            }
        }

        if (prevNode is null && nextNode is null)
        {
            return (null, result);
        }

        // Build new proxy chain node
        var chainNode = new ProfileItem
        {
            IndexId = $"inner-{Utils.GetGuid(false)}",
            ConfigType = EConfigType.ProxyChain,
            CoreType = AppManager.Instance.GetCoreType(node, node.ConfigType),
            Remarks = node.Remarks,
        };
        List<string?> childItems = [prevNode?.IndexId, node.IndexId, nextNode?.IndexId];
        var chainExtraItem = chainNode.GetProtocolExtra() with
        {
            GroupType = chainNode.ConfigType.ToString(),
            ChildItems = string.Join(",", childItems.Where(x => !x.IsNullOrEmpty())),
        };
        chainNode.SetProtocolExtra(chainExtraItem);
        return (chainNode, result);
    }

    /// <summary>
    ///     Dispatches registration to either <see cref="RegisterGroupNodeAsync" /> or
    ///     <see cref="RegisterSingleNodeAsync" /> based on the node's config type.
    /// </summary>
    private static async Task<NodeValidatorResult> RegisterNodeAsync(CoreConfigContext context, ProfileItem node)
    {
        if (node.ConfigType.IsGroupType())
        {
            return await RegisterGroupNodeAsync(context, node);
        }
        return await RegisterSingleNodeAsync(context, node);
    }

    /// <summary>
    ///     Validates a single (non-group) node and, on success, adds it to the proxy map
    ///     and records any domain addresses that should bypass the proxy.
    /// </summary>
    private static async Task<NodeValidatorResult> RegisterSingleNodeAsync(CoreConfigContext context, ProfileItem node)
    {
        if (node.ConfigType.IsGroupType())
        {
            return NodeValidatorResult.Empty();
        }

        var nodeValidatorResult = NodeValidator.Validate(node, context.RunCoreType);

        if (node.ConfigType == EConfigType.Outbound)
        {
            var addressFileName = node.Address;
            if (!File.Exists(addressFileName))
            {
                addressFileName = Utils.GetConfigPath(addressFileName);
            }
            if (!File.Exists(addressFileName))
            {
                nodeValidatorResult.Errors.Add(string.Format(ResUI.MsgCustomOutboundFileNotFound, node.Remarks, addressFileName));
            }
            try
            {
                var fileContent = await File.ReadAllTextAsync(addressFileName);
                context.CustomOutboundContent[node.IndexId] = fileContent;
            }
            catch
            {
                nodeValidatorResult.Errors.Add(string.Format(ResUI.MsgCustomOutboundFileNotFound, node.Remarks, addressFileName));
            }
        }

        var msgs = new List<string>([.. nodeValidatorResult.Errors, .. nodeValidatorResult.Warnings]);
        if (msgs.Count > 0)
        {
            Logging.SaveLog($"{node.Remarks}: {string.Join("; ", msgs)}");
        }
        if (!nodeValidatorResult.Success)
        {
            return nodeValidatorResult;
        }

        context.AllProxiesMap[node.IndexId] = node;

        var address = node.Address;
        if (Utils.IsDomain(address))
        {
            context.ProtectDomainList.Add(address);
        }

        // ech query server name protect
        if (!node.EchConfigList.IsNullOrEmpty())
        {
            var echQuerySni = node.Sni;
            if (node.StreamSecurity == Global.StreamSecurity
                && node.EchConfigList?.Contains("://") == true)
            {
                var idx = node.EchConfigList.IndexOf('+');
                echQuerySni = idx > 0 ? node.EchConfigList[..idx] : node.Sni;
            }

            if (Utils.IsDomain(echQuerySni))
            {
                context.ProtectDomainList.Add(echQuerySni);
            }
        }

        // PattN: Xray sends the ECH config query to the DNS server after the "+" (the whole value when there
        // is none) and resolves that server's domain itself; in TUN mode it would otherwise resolve through
        // the proxy, whose handshake waits for this query. sing-box never uses that server: it queries the
        // name protected above through its own DNS.
        if (context.RunCoreType != ECoreType.sing_box
            && node.StreamSecurity == Global.StreamSecurity
            && !node.EchConfigList.IsNullOrEmpty()
            && node.EchConfigList.Contains("://"))
        {
            var idx = node.EchConfigList.IndexOf('+');
            var echDnsServer = idx > 0 ? node.EchConfigList[(idx + 1)..] : node.EchConfigList;
            if (Uri.TryCreate(echDnsServer, UriKind.Absolute, out var echDnsUri) && Utils.IsDomain(echDnsUri.IdnHost))
            {
                context.ProtectDomainList.Add(echDnsUri.IdnHost);
            }
        }

        // xhttp downloadSettings address protect
        var xhttpExtra = node.GetTransportExtra().XhttpExtra;
        if (!string.IsNullOrEmpty(xhttpExtra)
            && JsonUtils.ParseJson(xhttpExtra) is JsonObject extra
            && extra.TryGetPropertyValue("downloadSettings", out var dsNode)
            && dsNode is JsonObject downloadSettings
            && downloadSettings.TryGetPropertyValue("address", out var dAddrNode)
            && dAddrNode is JsonValue dAddrValue
            && dAddrValue.TryGetValue(out string? dAddr)
            && !string.IsNullOrEmpty(dAddr)
            && Utils.IsDomain(dAddr))
        {
            context.ProtectDomainList.Add(dAddr);
        }

        // PattN: the servers of the ECH outbound, which the ECH config query is sent through
        if (NodeValidator.ValidateEchOutbound(node, out var echOutbound) == null && echOutbound != null)
        {
            foreach (var echServer in GetOutboundServerAddresses(echOutbound).Where(Utils.IsDomain))
            {
                context.ProtectDomainList.Add(echServer);
            }
        }

        return nodeValidatorResult;
    }

    /// <summary>
    ///     PattN: the servers an outbound written as JSON connects to: the address of each vnext and
    ///     servers entry, the address of the flat settings that newer configs use, and the host of each
    ///     WireGuard peer endpoint.
    /// </summary>
    private static IEnumerable<string> GetOutboundServerAddresses(JsonObject outbound)
    {
        if (outbound["settings"] is not JsonObject settings)
        {
            yield break;
        }
        var servers = new List<JsonObject> { settings };
        foreach (var key in new[] { "vnext", "servers" })
        {
            if (settings[key] is JsonArray entries)
            {
                servers.AddRange(entries.OfType<JsonObject>());
            }
        }
        foreach (var server in servers)
        {
            if (server["address"] is JsonValue address && address.TryGetValue<string>(out var value))
            {
                yield return value;
            }
        }
        if (settings["peers"] is JsonArray peers)
        {
            foreach (var peer in peers.OfType<JsonObject>())
            {
                // host:port, where an IPv6 host is in brackets and so never taken for a domain
                if (peer["endpoint"] is JsonValue endpoint && endpoint.TryGetValue<string>(out var value))
                {
                    var portColon = value.LastIndexOf(':');
                    yield return portColon > 0 ? value[..portColon] : value;
                }
            }
        }
    }

    /// <summary>
    ///     Entry point for registering a group node. Initialises the visited/ancestor sets
    ///     and delegates to <see cref="TraverseGroupNodeAsync" />.
    /// </summary>
    private static async Task<NodeValidatorResult> RegisterGroupNodeAsync(CoreConfigContext context,
        ProfileItem node)
    {
        if (!node.ConfigType.IsGroupType())
        {
            return NodeValidatorResult.Empty();
        }

        HashSet<string> ancestors = [node.IndexId];
        HashSet<string> globalVisited = [node.IndexId];
        return await TraverseGroupNodeAsync(context, node, globalVisited, ancestors);
    }

    private static async Task<bool> ContainsFullCustomChainChildAsync(
        List<ProfileItem> children, Dictionary<string, List<ProfileItem>> chainChildren)
    {
        foreach (var child in children)
        {
            if (child.ConfigType == EConfigType.Custom)
            {
                return true;
            }

            if (child.ConfigType.IsGroupType() && !chainChildren.ContainsKey(child.IndexId))
            {
                var (nested, _) = await GroupProfileManager.GetChildProfileItems(child);
                chainChildren[child.IndexId] = nested;
                if (await ContainsFullCustomChainChildAsync(nested, chainChildren))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Recursively walks the children of a group node, registering valid leaf nodes
    ///     and nested groups. Detects cycles via <paramref name="ancestorsGroup" /> and
    ///     deduplicates shared nodes via <paramref name="globalVisitedGroup" />.
    /// </summary>
    private static async Task<NodeValidatorResult> TraverseGroupNodeAsync(
        CoreConfigContext context,
        ProfileItem node,
        HashSet<string> globalVisitedGroup,
        HashSet<string> ancestorsGroup,
        Dictionary<string, List<ProfileItem>>? chainChildren = null)
    {
        var groupChildList = chainChildren is not null
            ? chainChildren[node.IndexId]
            : (await GroupProfileManager.GetChildProfileItems(node)).Items;
        List<string> childIndexIdList = [];
        var childNodeValidatorResult = NodeValidatorResult.Empty();
        // Reject the whole chain before registering children: removing the custom hop would
        // change its intended route, and a full configuration cannot become a single outbound.
        if (node.ConfigType == EConfigType.ProxyChain && chainChildren is null)
        {
            chainChildren = new() { [node.IndexId] = groupChildList };
            if (await ContainsFullCustomChainChildAsync(groupChildList, chainChildren))
            {
                childNodeValidatorResult.Errors.Add("A proxy chain cannot use a full custom configuration (including Serverless). Connect to that profile separately.");
                return childNodeValidatorResult;
            }
        }

        foreach (var childNode in groupChildList)
        {
            if (ancestorsGroup.Contains(childNode.IndexId))
            {
                childNodeValidatorResult.Errors.Add(
                    string.Format(ResUI.MsgGroupCycleDependency, node.Remarks, childNode.Remarks));
                continue;
            }

            if (globalVisitedGroup.Contains(childNode.IndexId))
            {
                childIndexIdList.Add(childNode.IndexId);
                continue;
            }

            if (!childNode.ConfigType.IsGroupType())
            {
                var childNodeResult = await RegisterSingleNodeAsync(context, childNode);
                childNodeValidatorResult.Warnings.AddRange(childNodeResult.Warnings.Select(w =>
                    string.Format(ResUI.MsgGroupChildNodeWarning, node.Remarks, childNode.Remarks, w)));
                childNodeValidatorResult.Errors.AddRange(childNodeResult.Errors.Select(e =>
                    string.Format(ResUI.MsgGroupChildNodeError, node.Remarks, childNode.Remarks, e)));
                if (!childNodeResult.Success)
                {
                    continue;
                }

                globalVisitedGroup.Add(childNode.IndexId);
                childIndexIdList.Add(childNode.IndexId);
                continue;
            }

            var newAncestorsGroup = new HashSet<string>(ancestorsGroup) { childNode.IndexId };
            var childGroupResult =
                await TraverseGroupNodeAsync(context, childNode, globalVisitedGroup, newAncestorsGroup, chainChildren);
            childNodeValidatorResult.Warnings.AddRange(childGroupResult.Warnings.Select(w =>
                string.Format(ResUI.MsgGroupChildGroupNodeWarning, node.Remarks, childNode.Remarks, w)));
            childNodeValidatorResult.Errors.AddRange(childGroupResult.Errors.Select(e =>
                string.Format(ResUI.MsgGroupChildGroupNodeError, node.Remarks, childNode.Remarks, e)));
            if (!childGroupResult.Success)
            {
                continue;
            }

            globalVisitedGroup.Add(childNode.IndexId);
            childIndexIdList.Add(childNode.IndexId);
        }

        if (childIndexIdList.Count == 0)
        {
            childNodeValidatorResult.Errors.Add(string.Format(ResUI.MsgGroupNoValidChildNode, node.Remarks));
            return childNodeValidatorResult;
        }
        childNodeValidatorResult.Warnings.AddRange(childNodeValidatorResult.Errors);
        childNodeValidatorResult.Errors.Clear();

        node.SetProtocolExtra(node.GetProtocolExtra() with { ChildItems = Utils.List2String(childIndexIdList) });
        context.AllProxiesMap[node.IndexId] = node;
        return childNodeValidatorResult;
    }
}
