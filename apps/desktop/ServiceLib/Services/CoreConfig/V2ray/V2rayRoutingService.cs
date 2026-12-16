namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigV2rayService
{
    private void GenRouting()
    {
        try
        {
            var manager = DesktopModuleManager.Instance;
            var modules = manager.QualifiedRules(context, out var filterExceptions);
            var isManagedFox = DesktopModuleManager.IsManagedFox(context.Node);
            if (context.IsTunEnabled)
            {
                var tunRules = JsonUtils.Deserialize<List<RulesItem4Ray>>(EmbedUtils.GetEmbedText(Global.V2raySampleTunRules));
                if (tunRules != null)
                {
                    _coreConfig.routing.rules.AddRange(tunRules);
                }

                var lstDirectExe = BuildRoutingDirectExe();
                if (lstDirectExe.Count > 0)
                {
                    _coreConfig.routing.rules.Add(new()
                    {
                        inboundTag = ["tun"],
                        port = "53",
                        process = lstDirectExe,
                        outboundTag = Global.DnsOutboundTag,
                    });
                    _coreConfig.routing.rules.Add(new()
                    {
                        inboundTag = ["tun"],
                        process = lstDirectExe,
                        outboundTag = Global.DirectTag,
                    });
                }
                if (!isManagedFox)
                {
                    // Browsers aggressively prefer QUIC (UDP 443). Forwarding UDP through
                    // standard proxy tunnels is unreliable on many networks and a broken QUIC session
                    // surfaces as ERR_QUIC_PROTOCOL_ERROR in the browser. Block it so
                    // clients fall back to TCP/TLS, while keeping Fox UDP (voice/video/QUIC) intact
                    // unless the user explicitly enables Block UDP 443.
                    _managedUdp443Rule = new RulesItem4Ray
                    {
                        type = "field",
                        port = "443",
                        network = "udp",
                        outboundTag = Global.BlockTag,
                    };
                    _coreConfig.routing.rules.Add(_managedUdp443Rule);
                }
                // "socks" is included for setups that feed TUN traffic in via tun2socks
                _coreConfig.routing.rules.Add(new()
                {
                    inboundTag = ["tun", "socks"],
                    port = "53",
                    outboundTag = Global.DnsOutboundTag,
                });
            }
            if (_coreConfig.routing?.rules != null)
            {
                _coreConfig.routing.domainStrategy = _config.RoutingBasicItem.DomainStrategy;

                var hasTrackingDomains = modules.Tracking && ManagedConnectionAdBlock.HasRemaining(filterExceptions, tracking: true);
                if (DesktopModuleManager.FromGeneration(context).Evaluate(DesktopConnectionModule.Tracking) ==
                    DesktopModuleCompatibility.Supported)
                    _trackingConfiguration = !modules.Tracking ? DesktopManagedFilterConfiguration.NotRequested :
                        !hasTrackingDomains ? DesktopManagedFilterConfiguration.AllFamiliesExcepted : DesktopManagedFilterConfiguration.Unknown;
                manager.Materialize(DesktopConnectionModule.Tracking, hasTrackingDomains,
                    () => _managedTrackingRule = new RulesItem4Ray()
                    {
                        type = "field",
                        domain = ManagedConnectionAdBlock.XrayTrackingDomains(filterExceptions),
                        outboundTag = Global.BlockTag,
                    }, _coreConfig.routing.rules);
                if (!modules.Udp443 && DesktopModuleManager.FromGeneration(context).Evaluate(DesktopConnectionModule.Udp443) ==
                    DesktopModuleCompatibility.Supported)
                    _udp443Configuration = DesktopManagedFilterConfiguration.NotRequested;
                manager.Materialize(DesktopConnectionModule.Udp443, modules.Udp443 && !_coreConfig.routing.rules.Any(rule =>
                    rule.network == "udp" && rule.port == "443" && rule.outboundTag == Global.BlockTag &&
                    rule.inboundTag is not { Count: > 0 } && rule.domain is not { Count: > 0 } && rule.ip is not { Count: > 0 }),
                    () => _managedUdp443Rule = new RulesItem4Ray { type = "field", network = "udp", port = "443", outboundTag = Global.BlockTag },
                    _coreConfig.routing.rules);

                var routing = context.RoutingItem;
                var hasOnlyDomainFilter = _config.RoutingBasicItem.DomainFilterMode == "only"
                    && (_config.RoutingBasicItem.DomainFilterList?
                        .Select(NormalizeDomainFilterEntry)
                        .Any(x => x.IsNotEmpty()) ?? false);
                if (isManagedFox && !hasOnlyDomainFilter)
                {
                    _coreConfig.routing.rules.Add(new()
                    {
                        type = "field",
                        domain = ["domain:api.ip.sb", "domain:ipinfo.io", "domain:api.country.is", "domain:api-ipv4.ip.sb", "domain:api.ipapi.is", "domain:speed.cloudflare.com"],
                        outboundTag = Global.ProxyTag,
                    });
                }
                if (routing != null)
                {
                    if (routing.DomainStrategy.IsNotEmpty())
                    {
                        _coreConfig.routing.domainStrategy = routing.DomainStrategy;
                    }
                    var rules = JsonUtils.Deserialize<List<RulesItem>>(routing.RuleSet);
                    foreach (var item in rules)
                    {
                        if (!item.Enabled)
                        {
                            continue;
                        }

                        if (item.RuleType == ERuleType.DNS)
                        {
                            continue;
                        }

                        if (isManagedFox && DesktopModuleManager.IsFoxIranBypassRule(item))
                        {
                            continue;
                        }

                        var item2 = JsonUtils.Deserialize<RulesItem4Ray>(JsonUtils.Serialize(item));
                        GenRoutingUserRule(item2);
                    }
                }
                var hasAdvertisingDomains = modules.Advertising && ManagedConnectionAdBlock.HasRemaining(filterExceptions, tracking: false);
                if (DesktopModuleManager.FromGeneration(context).Evaluate(DesktopConnectionModule.Advertising) ==
                    DesktopModuleCompatibility.Supported)
                    _advertisingConfiguration = !modules.Advertising ? DesktopManagedFilterConfiguration.NotRequested :
                        !hasAdvertisingDomains ? DesktopManagedFilterConfiguration.AllFamiliesExcepted : DesktopManagedFilterConfiguration.Unknown;
                manager.Materialize(DesktopConnectionModule.Advertising, hasAdvertisingDomains,
                    () => _managedAdvertisingRule = new RulesItem4Ray()
                    {
                        type = "field",
                        domain = ManagedConnectionAdBlock.XrayDomains(filterExceptions),
                        outboundTag = Global.BlockTag,
                    }, _coreConfig.routing.rules);
                if (manager.CanApplyExtraManagedRouting(context))
                {
                    var insertAt = 0;
                    while (insertAt < _coreConfig.routing.rules.Count &&
                        (_coreConfig.routing.rules[insertAt].outboundTag == Global.DnsOutboundTag ||
                         (_coreConfig.routing.rules[insertAt].inboundTag?.Contains("tun") == true &&
                          _coreConfig.routing.rules[insertAt].outboundTag is Global.DirectTag or Global.BlockTag)))
                    {
                        insertAt++;
                    }

                    void InsertManagedRule(RulesItem4Ray rule)
                    {
                        _coreConfig.routing.rules.Insert(insertAt, rule);
                        insertAt++;
                    }

                    if (!_coreConfig.routing.rules.Any(rule =>
                        rule.outboundTag == Global.BlockTag && rule.network == "udp" && rule.port == "1900"))
                    {
                        InsertManagedRule(new RulesItem4Ray
                        {
                            type = "field",
                            network = "udp",
                            port = "1900",
                            outboundTag = Global.BlockTag,
                        });
                    }
                    if (!_coreConfig.routing.rules.Any(rule =>
                        rule.outboundTag == Global.BlockTag && rule.ip?.Contains("224.0.0.0/3") == true))
                    {
                        InsertManagedRule(new RulesItem4Ray
                        {
                            type = "field",
                            ip = ["224.0.0.0/3", "239.255.255.250", "ff00::/8"],
                            outboundTag = Global.BlockTag,
                        });
                    }
                    if (_config.GuiItem.AllowLocalNetworkAccess)
                    {
                        InsertManagedRule(new RulesItem4Ray
                        {
                            type = "field",
                            ip = ManagedConnectionAdBlock.LocalPrivateCidrs(),
                            outboundTag = Global.DirectTag,
                        });
                    }
                    if (_config.GuiItem.BlockThreatDomains)
                    {
                        InsertManagedRule(new RulesItem4Ray
                        {
                            type = "field",
                            domain = ManagedConnectionAdBlock.XrayThreatDomains(),
                            outboundTag = Global.BlockTag,
                        });
                    }
                    if (_config.GuiItem.EnableIranSmartRouting && !isManagedFox)
                    {
                        var hasGeosite = File.Exists(Utils.GetBinPath("geosite.dat"));
                        var hasGeoip = File.Exists(Utils.GetBinPath("geoip.dat"));
                        InsertManagedRule(new RulesItem4Ray
                        {
                            type = "field",
                            domain = ManagedConnectionAdBlock.XrayIranDomains(includeGeosite: hasGeosite),
                            outboundTag = Global.DirectTag,
                        });
                        if (hasGeoip)
                        {
                            InsertManagedRule(new RulesItem4Ray
                            {
                                type = "field",
                                ip = ["geoip:ir"],
                                outboundTag = Global.DirectTag,
                            });
                        }
                    }
                    if (_config.GuiItem.ProtectIpv6Leak && !_coreConfig.routing.rules.Any(rule =>
                        rule.outboundTag == Global.BlockTag && rule.ip?.Contains("::/0") == true))
                    {
                        _coreConfig.routing.rules.Add(new RulesItem4Ray
                        {
                            type = "field",
                            ip = ["::/0"],
                            outboundTag = Global.BlockTag,
                        });
                    }
                }
                AddDomainFilterRules();
                if (context.IsTunEnabled)
                {
                    var processDirect = (JsonUtils.Deserialize<List<RulesItem>>(context.RoutingItem?.RuleSet ?? "[]") ?? [])
                        .Where(x => x.Enabled && x.OutboundTag == Global.DirectTag && x.Process?.Count > 0)
                        .Select(x => {
                            var rule = JsonUtils.Deserialize<RulesItem4Ray>(JsonUtils.Serialize(x));
                            rule.type = "field"; rule.domain = null; rule.ip = null;
                            rule.process = ProcessRoutingPolicy.Normalize(x.Process!);
                            if (rule.inboundTag is not { Count: > 0 }) rule.inboundTag = ["tun"];
                            return rule;
                        })
                        .Where(r => r.process is { Count: > 0 })
                        .ToList();
                    if (processDirect.Count > 0)
                        _coreConfig.routing.rules.InsertRange(0, processDirect);
                }
                var balancerTagList = _coreConfig.routing.balancers
                    ?.Select(p => p.tag)
                    .ToList() ?? [];
                if (balancerTagList.Count > 0)
                {
                    foreach (var rulesItem in _coreConfig.routing.rules.Where(r => balancerTagList.Contains(r.outboundTag + Global.BalancerTagSuffix)))
                    {
                        rulesItem.balancerTag = rulesItem.outboundTag + Global.BalancerTagSuffix;
                        rulesItem.outboundTag = null;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private void AddDomainFilterRules()
    {
        var domains = _config.RoutingBasicItem.DomainFilterList;
        var mode = _config.RoutingBasicItem.DomainFilterMode;
        if (domains is not { Count: > 0 } || mode == "off") return;

        var normalizedDomains = domains
            .Select(NormalizeDomainFilterEntry)
            .Where(x => x.IsNotEmpty())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalizedDomains.Count == 0) return;

        _coreConfig.routing.rules.Insert(0, new RulesItem4Ray
        {
            type = "field",
            domain = normalizedDomains,
            outboundTag = mode == "only" ? Global.ProxyTag : Global.DirectTag,
        });
        if (mode == "only")
        {
            // Xray uses first-match routing. An explicit final rule is deterministic and
            // avoids mutating an unrelated user rule when "only these domains" is enabled.
            _coreConfig.routing.rules.Add(new RulesItem4Ray
            {
                type = "field",
                network = "tcp,udp",
                outboundTag = Global.DirectTag,
            });
        }
    }

    private static string NormalizeDomainFilterEntry(string value)
    {
        var domain = value.Trim();
        if (Uri.TryCreate(domain, UriKind.Absolute, out var uri) && uri.Host.IsNotEmpty())
        {
            domain = uri.Host;
        }
        domain = domain.Trim().Trim('.');
        if (domain.IsNullOrEmpty()) return string.Empty;
        return domain.StartsWith("domain:", StringComparison.OrdinalIgnoreCase)
            || domain.StartsWith("full:", StringComparison.OrdinalIgnoreCase)
            || domain.StartsWith("regexp:", StringComparison.OrdinalIgnoreCase)
            || domain.StartsWith("geosite:", StringComparison.OrdinalIgnoreCase)
            ? domain
            : $"domain:{domain}";
    }

    private void GenRoutingUserRule(RulesItem4Ray? userRule)
    {
        try
        {
            if (userRule == null)
            {
                return;
            }
            userRule.outboundTag = GenRoutingUserRuleOutbound(userRule.outboundTag ?? Global.ProxyTag);

            if (userRule.port.IsNullOrEmpty())
            {
                userRule.port = null;
            }
            if (userRule.network.IsNullOrEmpty())
            {
                userRule.network = null;
            }
            if (userRule.domain?.Count == 0)
            {
                userRule.domain = null;
            }
            if (userRule.ip?.Count == 0)
            {
                userRule.ip = null;
            }
            if (userRule.protocol?.Count == 0)
            {
                userRule.protocol = null;
            }
            if (userRule.inboundTag?.Count == 0)
            {
                userRule.inboundTag = null;
            }
            if (userRule.process?.Count == 0)
            {
                userRule.process = null;
            }

            var hasDomainIp = false;
            if (userRule.domain?.Count > 0)
            {
                var it = JsonUtils.DeepCopy(userRule);
                it.ip = null;
                it.process = null;
                it.type = "field";
                for (var k = it.domain.Count - 1; k >= 0; k--)
                {
                    if (it.domain[k].StartsWith('#'))
                    {
                        it.domain.RemoveAt(k);
                    }
                    it.domain[k] = it.domain[k].Replace(Global.RoutingRuleComma, ",");
                }
                _coreConfig.routing.rules.Add(it);
                hasDomainIp = true;
            }
            if (userRule.ip?.Count > 0)
            {
                var it = JsonUtils.DeepCopy(userRule);
                it.domain = null;
                it.process = null;
                it.type = "field";
                _coreConfig.routing.rules.Add(it);
                hasDomainIp = true;
            }
            if (userRule.process?.Count > 0)
            {
                if (context.IsTunEnabled)
                {
                    var it = JsonUtils.DeepCopy(userRule);
                    it.domain = null;
                    it.ip = null;
                    it.type = "field";
                    if (it.inboundTag is not { Count: > 0 }) it.inboundTag = ["tun"];
                    _coreConfig.routing.rules.Add(it);
                }
                hasDomainIp = true;
            }
            if (!hasDomainIp)
            {
                if (userRule.port.IsNotEmpty()
                    || userRule.protocol?.Count > 0
                    || userRule.inboundTag?.Count > 0
                    || userRule.network != null
                    )
                {
                    var it = JsonUtils.DeepCopy(userRule);
                    it.type = "field";
                    _coreConfig.routing.rules.Add(it);
                }
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
        }
    }

    private string GenRoutingUserRuleOutbound(string outboundTag)
    {
        if (Global.OutboundTags.Contains(outboundTag))
        {
            return outboundTag;
        }

        var node = context.AllProxiesMap.GetValueOrDefault($"remark:{outboundTag}");

        if (node == null
            || (!Global.XraySupportConfigType.Contains(node.ConfigType)
            && !node.ConfigType.IsGroupType()
            && node.ConfigType is not EConfigType.Outbound))
        {
            return Global.ProxyTag;
        }

        var tag = $"{node.IndexId}-{Global.ProxyTag}-{node.Remarks}";
        if (_coreConfig.outbounds.Any(p => p.tag.StartsWith(tag)))
        {
            return tag;
        }

        var proxyOutbounds = new CoreConfigV2rayService(context with { Node = node, }).BuildAllProxyOutbounds(tag);
        _coreConfig.outbounds.AddRange(proxyOutbounds);
        if (proxyOutbounds.Count(n => n.tag.StartsWith(tag)) > 1)
        {
            var multipleLoad = node.GetProtocolExtra().MultipleLoad ?? EMultipleLoad.LeastPing;
            GenObservatory(multipleLoad, tag);
            GenBalancer(multipleLoad, tag);
        }

        return tag;
    }

    private RulesItem4Ray BuildFinalRule(bool useBalancer = true)
    {
        var finalRule = new RulesItem4Ray()
        {
            type = "field",
            network = "tcp,udp",
            outboundTag = Global.ProxyTag,
        };
        var balancer = useBalancer
            ? _coreConfig?.routing?.balancers?.FirstOrDefault(b => b.tag == Global.ProxyTag + Global.BalancerTagSuffix, null)
            : null;
        var domainStrategy = _coreConfig.routing?.domainStrategy ?? Global.AsIs;
        if (balancer is not null)
        {
            finalRule.outboundTag = null;
            finalRule.balancerTag = balancer.tag;
        }
        if (domainStrategy == Global.IPIfNonMatch)
        {
            finalRule.network = null;
            finalRule.ip = ["0.0.0.0/0", "::/0"];
        }
        return finalRule;
    }

    private List<string> BuildRoutingDirectExe()
    {
        var directExeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "dicode-fox", "aether", "usque", "psiphon-tunnel-core", "lyrebird", "tor" };

        directExeSet.Add(Utils.GetExeName("dicode-fox"));
        directExeSet.Add(Utils.GetBinPath(Utils.GetExeName("dicode-fox"), "fox"));
        directExeSet.Add(Utils.GetExeName("usque"));
        directExeSet.Add(Utils.GetBinPath(Utils.GetExeName("usque"), "usque"));

        var allCoreInfo = CoreInfoManager.Instance.GetCoreInfo();

        foreach (var coreConfig in allCoreInfo)
        {
            if (!context.ProtectCoreTypeList.Contains(coreConfig.CoreType))
            {
                continue;
            }
            if (coreConfig.CoreType == ECoreType.v2rayN)
            {
                continue;
            }
            if (coreConfig.CoreExes == null)
            {
                continue;
            }
            if (coreConfig.CoreType == ECoreType.Xray)
            {
                directExeSet.Add("xray/");
                continue;
            }
            foreach (var baseExeName in coreConfig.CoreExes)
            {
                //directExeSet.Add(Utils.GetExeName(baseExeName));
                var exePath = CoreInfoManager.Instance.GetCoreExecFile(coreConfig, out _);
                if (!exePath.IsNullOrEmpty())
                {
                    directExeSet.Add(exePath);
                }
            }
        }
        //directExeSet.Add("xray/");
        directExeSet.Add("self/");

        return directExeSet.ToList();
    }
}
