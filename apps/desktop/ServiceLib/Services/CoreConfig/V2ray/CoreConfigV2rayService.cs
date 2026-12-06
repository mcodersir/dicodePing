namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigV2rayService(CoreConfigContext context)
{
    private static readonly string _tag = "CoreConfigV2rayService";
    private readonly Config _config = context.AppConfig;
    private readonly ProfileItem _node = context.Node;

    private V2rayConfig _coreConfig = new();
    private RulesItem4Ray? _managedAdvertisingRule;
    private RulesItem4Ray? _managedTrackingRule;
    private RulesItem4Ray? _managedUdp443Rule;
    private DesktopManagedFilterConfiguration _advertisingConfiguration;
    private DesktopManagedFilterConfiguration _trackingConfiguration;
    private DesktopManagedFilterConfiguration _udp443Configuration;

    private DesktopManualRoutingGenerationBuilder<RulesItem4Ray>? _manualRouting;

    #region public gen function

    public List<Inbounds4Ray> GenerateRuntimeInbounds()
    {
        GenInbounds();
        return _coreConfig.inbounds;
    }

    public RetResult GenerateClientConfigContent()
    {
        var ret = new RetResult();
        _managedAdvertisingRule = _managedTrackingRule = _managedUdp443Rule = null;
        _advertisingConfiguration = _trackingConfiguration = _udp443Configuration = DesktopManagedFilterConfiguration.Unknown;
        try
        {
            if (_node == null
                || !_node.IsValid())
            {
                ret.Msg = ResUI.CheckServerSettings;
                return ret;
            }

            if (_node.GetNetwork() is nameof(ETransport.quic))
            {
                ret.Msg = ResUI.Incorrectconfiguration + $" - {_node.GetNetwork()}";
                return ret;
            }

            ret.Msg = ResUI.InitialConfiguration;

            var result = EmbedUtils.GetEmbedText(Global.V2raySampleClient);
            if (result.IsNullOrEmpty())
            {
                ret.Msg = ResUI.FailedGetDefaultConfiguration;
                return ret;
            }

            _coreConfig = JsonUtils.Deserialize<V2rayConfig>(result);
            if (_coreConfig == null)
            {
                ret.Msg = ResUI.FailedGenDefaultConfiguration;
                return ret;
            }

            // PattN: the ECH outbounds of this config are collected while its outbounds are built
            context.EchOutbounds.Clear();
            GenLog();

            GenInbounds();

            GenOutbounds();

            // Only observe the normal connection generator, never test/rebuild paths.
            _manualRouting = DesktopManualRoutingGenerationBuilder<RulesItem4Ray>.Supports(context, ECoreType.Xray)
                ? new() : null;
            GenRouting();

            GenDns();

            if (context.IsTunEnabled)
            {
                // PattN: with the TUN inbound, freedom must resolve domain targets via the built-in
                // DNS instead of the OS resolver, whose queries would detour back through the tun
                var directOutbound = _coreConfig.outbounds.FirstOrDefault(t => t is { protocol: "freedom", tag: Global.DirectTag });
                if (directOutbound != null)
                {
                    directOutbound.streamSettings ??= new();
                    directOutbound.streamSettings.sockopt ??= new();
                    directOutbound.streamSettings.sockopt.domainStrategy ??= "ForceIP";
                }
            }

            GenStatistic();

            if (_config.CoreBasicItem.EnableFragment)
            {
                ApplyOutboundFragment();
            }
            if (_config.CoreBasicItem.EnableFinalFragment)
            {
                ApplyFinalFragment();
            }

            var finalRule = BuildFinalRule();
            if (!string.IsNullOrEmpty(finalRule?.balancerTag))
            {
                _coreConfig.routing.rules.Add(finalRule);
            }

            var coreConfigContent = ApplyFinalConfigModifiers();
            // PattN: the ECH outbounds go after every other outbound
            var echOutboundError = AppendEchOutbounds(ref coreConfigContent);
            if (echOutboundError != null)
            {
                ret.Msg = echOutboundError;
                return ret;
            }

            ret.Msg = string.Format(ResUI.SuccessfulConfiguration, "");
            ret.Success = true;
            ret.Data = coreConfigContent;
            if (_manualRouting is not null &&
                DesktopManualRoutingGenerationBuilder<RulesItem4Ray>.Supports(context, ECoreType.Xray))
            {
                ret.ManualRoutingGeneration = _manualRouting.Finish(_coreConfig.routing.rules, coreConfigContent, "routing");
            }
            if (context.RunCoreType == ECoreType.Xray && !context.IsTunEnabled &&
                !context.UseEntryHop && context.FullConfigTemplate is not { Enabled: true } &&
                context.CustomOutboundMap.Count == 0 && context.CustomOutboundContent.Count == 0 &&
                context.EchOutbounds.Count == 0)
            {
                ret.ManagedFilterStartup = new(
                    Observe(_managedAdvertisingRule, _advertisingConfiguration),
                    Observe(_managedTrackingRule, _trackingConfiguration),
                    ObserveUdp443());
            }
            return ret;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            ret.Msg = ResUI.FailedGenDefaultConfiguration;
            return ret;
        }
        finally
        {
            _manualRouting = null;
        }
    }

    private DesktopManagedFilterConfiguration Observe(RulesItem4Ray? rule, DesktopManagedFilterConfiguration fallback) =>
        rule is { type: "field", outboundTag: Global.BlockTag, balancerTag: null, domain.Count: > 0 } &&
        _coreConfig.routing.rules.Any(candidate => ReferenceEquals(candidate, rule))
            ? DesktopManagedFilterConfiguration.RuleIncluded : fallback;

    private DesktopManagedFilterConfiguration ObserveUdp443() =>
        _managedUdp443Rule is
        {
            type: "field", outboundTag: Global.BlockTag, balancerTag: null, network: "udp", port: "443",
            inboundTag: null, domain: null, ip: null, process: null, protocol: null,
        } rule && _coreConfig.routing.rules.Any(candidate => ReferenceEquals(candidate, rule))
            ? DesktopManagedFilterConfiguration.RuleIncluded : _udp443Configuration;

    public RetResult GenerateClientSpeedtestConfig(List<ServerTestItem> selecteds)
    {
        var ret = new RetResult();
        try
        {
            ret.Msg = ResUI.InitialConfiguration;

            var result = EmbedUtils.GetEmbedText(Global.V2raySampleClient);
            var txtOutbound = EmbedUtils.GetEmbedText(Global.V2raySampleOutbound);
            if (result.IsNullOrEmpty() || txtOutbound.IsNullOrEmpty())
            {
                ret.Msg = ResUI.FailedGetDefaultConfiguration;
                return ret;
            }

            _coreConfig = JsonUtils.Deserialize<V2rayConfig>(result);
            if (_coreConfig == null)
            {
                ret.Msg = ResUI.FailedGenDefaultConfiguration;
                return ret;
            }

            var (lstIpEndPoints, lstTcpConns) = Utils.GetActiveNetworkInfo();

            // PattN: the ECH outbounds of this config are collected while its outbounds are built
            context.EchOutbounds.Clear();
            GenLog();
            _coreConfig.inbounds.Clear();
            _coreConfig.outbounds.Clear();
            _coreConfig.routing.rules.Clear();

            var initPort = AppManager.Instance.GetLocalPort(EInboundProtocol.speedtest);

            foreach (var it in selecteds)
            {
                if (!(Global.XraySupportConfigType.Contains(it.ConfigType) || it.ConfigType.IsGroupType() || it.ConfigType is EConfigType.Outbound))
                {
                    continue;
                }
                if (!it.ConfigType.IsComplexType() && it.Port <= 0)
                {
                    continue;
                }
                var actIndexId = context.ServerTestItemMap.GetValueOrDefault(it.IndexId, it.IndexId);
                var item = context.AllProxiesMap.GetValueOrDefault(actIndexId);
                if (item is null || item.ConfigType is EConfigType.Custom || !item.IsValid())
                {
                    continue;
                }

                //find unused port
                var port = initPort;
                for (var k = initPort; k < Global.MaxPort; k++)
                {
                    if (lstIpEndPoints?.FindIndex(_it => _it.Port == k) >= 0)
                    {
                        continue;
                    }
                    if (lstTcpConns?.FindIndex(_it => _it.LocalEndPoint.Port == k) >= 0)
                    {
                        continue;
                    }
                    //found
                    port = k;
                    initPort = port + 1;
                    break;
                }

                //Port In Used
                if (lstIpEndPoints?.FindIndex(_it => _it.Port == port) >= 0)
                {
                    continue;
                }
                it.Port = port;
                it.AllowTest = true;

                //inbound
                Inbounds4Ray inbound = new()
                {
                    listen = Global.Loopback,
                    port = port,
                    protocol = nameof(EInboundProtocol.mixed),
                    settings = new Inboundsettings4Ray()
                    {
                        udp = true,
                        auth = "noauth"
                    },
                };
                inbound.tag = inbound.protocol + inbound.port.ToString();
                _coreConfig.inbounds.Add(inbound);

                var tag = Global.ProxyTag + inbound.port.ToString();
                var isBalancer = false;
                //outbound
                var proxyOutbounds =
                    new CoreConfigV2rayService(context with { Node = item }).BuildAllProxyOutbounds(tag);
                _coreConfig.outbounds.AddRange(proxyOutbounds);
                if (proxyOutbounds.Count(n => n.tag.StartsWith(tag)) > 1)
                {
                    isBalancer = true;
                    var multipleLoad = _node.GetProtocolExtra().MultipleLoad ?? EMultipleLoad.LeastPing;
                    GenObservatory(multipleLoad, tag);
                    GenBalancer(multipleLoad, tag);
                }

                //rule
                RulesItem4Ray rule = new()
                {
                    inboundTag = [inbound.tag],
                    outboundTag = tag,
                    type = "field"
                };
                if (isBalancer)
                {
                    rule.balancerTag = tag + Global.BalancerTagSuffix;
                    rule.outboundTag = null;
                }
                _coreConfig.routing.rules.Add(rule);
            }

            if (_config.CoreBasicItem.EnableFragment)
            {
                ApplyOutboundFragment();
            }
            if (_config.CoreBasicItem.EnableFinalFragment)
            {
                ApplyFinalFragment();
            }
            ApplyOutboundBindInterface();
            ApplyOutboundSendThrough();
            var coreConfigContent = ApplyCustomOutboundReplace();
            // PattN: the ECH outbounds go after every other outbound
            var echOutboundError = AppendEchOutbounds(ref coreConfigContent);
            if (echOutboundError != null)
            {
                ret.Msg = echOutboundError;
                return ret;
            }

            //ret.Msg =string.Format(ResUI.SuccessfulConfiguration"), node.getSummary());
            ret.Success = true;
            ret.Data = coreConfigContent;
            return ret;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            ret.Msg = ResUI.FailedGenDefaultConfiguration;
            return ret;
        }
    }

    public RetResult GenerateClientSpeedtestConfig(int port)
    {
        var ret = new RetResult();
        try
        {
            if (_node == null
                || !_node.IsValid())
            {
                ret.Msg = ResUI.CheckServerSettings;
                return ret;
            }

            if (_node.GetNetwork() is nameof(ETransport.quic))
            {
                ret.Msg = ResUI.Incorrectconfiguration + $" - {_node.GetNetwork()}";
                return ret;
            }

            var result = EmbedUtils.GetEmbedText(Global.V2raySampleClient);
            if (result.IsNullOrEmpty())
            {
                ret.Msg = ResUI.FailedGetDefaultConfiguration;
                return ret;
            }

            _coreConfig = JsonUtils.Deserialize<V2rayConfig>(result);
            if (_coreConfig == null)
            {
                ret.Msg = ResUI.FailedGenDefaultConfiguration;
                return ret;
            }

            // PattN: the ECH outbounds of this config are collected while its outbounds are built
            context.EchOutbounds.Clear();
            GenLog();
            GenOutbounds();

            _coreConfig.routing.domainStrategy = Global.AsIs;
            _coreConfig.routing.rules.Clear();
            _coreConfig.inbounds.Clear();
            _coreConfig.inbounds.Add(new()
            {
                tag = $"{EInboundProtocol.socks}{port}",
                listen = Global.Loopback,
                port = port,
                protocol = nameof(EInboundProtocol.mixed),
                settings = new Inboundsettings4Ray()
                {
                    udp = true,
                    auth = "noauth"
                },
            });

            _coreConfig.routing.rules.Add(BuildFinalRule());

            if (_config.CoreBasicItem.EnableFragment)
            {
                ApplyOutboundFragment();
            }
            if (_config.CoreBasicItem.EnableFinalFragment)
            {
                ApplyFinalFragment();
            }
            ApplyOutboundBindInterface();
            ApplyOutboundSendThrough();

            var coreConfigContent = ApplyCustomOutboundReplace();
            // PattN: the ECH outbounds go after every other outbound
            var echOutboundError = AppendEchOutbounds(ref coreConfigContent);
            if (echOutboundError != null)
            {
                ret.Msg = echOutboundError;
                return ret;
            }

            ret.Msg = string.Format(ResUI.SuccessfulConfiguration, "");
            ret.Success = true;
            ret.Data = coreConfigContent;
            return ret;
        }
        catch (Exception ex)
        {
            Logging.SaveLog(_tag, ex);
            ret.Msg = ResUI.FailedGenDefaultConfiguration;
            return ret;
        }
    }

    #endregion public gen function
}
