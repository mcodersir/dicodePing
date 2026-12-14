namespace ServiceLib.Handler;

public static class EntryHopConfiguration
{
    public const string Tag = "dicode-entry-hop";
    public const string StandaloneNodeId = "__dicode_entry_standalone__";
    public const string ExitUpstreamInboundTag = "dicode-exit-upstream";
    public const string ExitUpstreamOutboundTag = "dicode-upstream";

    public static bool IsStandaloneNode(ProfileItem? node) =>
        node is not null &&
        (string.Equals(node.IndexId, StandaloneNodeId, StringComparison.Ordinal) ||
         (node.ConfigType == EConfigType.SOCKS &&
          string.Equals(node.Address, Global.Loopback, StringComparison.OrdinalIgnoreCase) &&
          string.Equals(node.Remarks, "WARP / EntryHop", StringComparison.Ordinal)));

    private static JsonObject CreateSocksOutbound(ECoreType coreType, string tag, int port) =>
        coreType == ECoreType.sing_box
            ? new JsonObject { ["type"] = "socks", ["tag"] = tag, ["server"] = Global.Loopback, ["server_port"] = port, ["version"] = "5" }
            : new JsonObject { ["protocol"] = "socks", ["tag"] = tag, ["settings"] = new JsonObject { ["servers"] = new JsonArray(new JsonObject { ["address"] = Global.Loopback, ["port"] = port }) } };

    public static string Apply(string content, CoreConfigContext context)
    {
        var role = context.AppConfig.EntryHopItem.NormalizedChainRole;
        if (!context.UseEntryHop || (FoxProfiles.Read(context.Node) is not null && role != "exit")) return content;
        if (context.Node.ConfigType == EConfigType.Custom)
            throw new InvalidOperationException(ResUI.DicodeEntryCustomUnsupported);
        var root = JsonNode.Parse(content) as JsonObject ?? throw new InvalidOperationException("Invalid generated configuration");
        var outbounds = root["outbounds"] as JsonArray ?? throw new InvalidOperationException("Missing outbounds");
        var port = context.AppConfig.EntryHopItem.Port;
        if (port is < 1024 or > 65535) throw new InvalidOperationException("Invalid entry-hop port");

        var isStandalone = role == "standalone" || IsStandaloneNode(context.Node);
        if (isStandalone)
        {
            for (var i = outbounds.Count - 1; i >= 0; i--)
            {
                var tag = outbounds[i]?["tag"]?.GetValue<string>();
                if (tag is Global.ProxyTag or Tag)
                    outbounds.RemoveAt(i);
            }
            outbounds.Insert(0, CreateSocksOutbound(context.RunCoreType, Global.ProxyTag, port));
            return root.ToJsonString();
        }

        if (role == "exit")
        {
            var proxyOutbound = outbounds.OfType<JsonObject>()
                .FirstOrDefault(o => string.Equals(o["tag"]?.GetValue<string>(), Global.ProxyTag, StringComparison.Ordinal));
            if (proxyOutbound is null)
            {
                outbounds.Insert(0, CreateSocksOutbound(context.RunCoreType, Global.ProxyTag, port));
                return root.ToJsonString();
            }

            proxyOutbound["tag"] = ExitUpstreamOutboundTag;
            outbounds.Insert(0, CreateSocksOutbound(context.RunCoreType, Global.ProxyTag, port));

            var upstreamPort = context.ExitUpstreamPort is >= 1024 and <= 65535
                ? context.ExitUpstreamPort
                : (port < 65535 ? port + 1 : port - 1);

            var inbounds = root["inbounds"] as JsonArray ?? new JsonArray();
            for (var i = inbounds.Count - 1; i >= 0; i--)
            {
                if (string.Equals(inbounds[i]?["tag"]?.GetValue<string>(), ExitUpstreamInboundTag, StringComparison.Ordinal))
                    inbounds.RemoveAt(i);
            }
            inbounds.Add(context.RunCoreType == ECoreType.sing_box
                ? new JsonObject { ["type"] = "socks", ["tag"] = ExitUpstreamInboundTag, ["listen"] = Global.Loopback, ["listen_port"] = upstreamPort }
                : new JsonObject { ["protocol"] = "socks", ["tag"] = ExitUpstreamInboundTag, ["listen"] = Global.Loopback, ["port"] = upstreamPort, ["settings"] = new JsonObject { ["auth"] = "noauth", ["udp"] = true } });
            root["inbounds"] = inbounds;

            if (context.RunCoreType == ECoreType.sing_box)
            {
                var route = root["route"] as JsonObject ?? new JsonObject();
                var rules = route["rules"] as JsonArray ?? new JsonArray();
                rules.Insert(0, new JsonObject
                {
                    ["inbound"] = new JsonArray(ExitUpstreamInboundTag),
                    ["outbound"] = ExitUpstreamOutboundTag,
                });
                route["rules"] = rules;
                root["route"] = route;
            }
            else
            {
                var routing = root["routing"] as JsonObject ?? new JsonObject();
                var rules = routing["rules"] as JsonArray ?? new JsonArray();
                rules.Insert(0, new JsonObject
                {
                    ["type"] = "field",
                    ["inboundTag"] = new JsonArray(ExitUpstreamInboundTag),
                    ["outboundTag"] = ExitUpstreamOutboundTag,
                });
                routing["rules"] = rules;
                root["routing"] = routing;
            }
            return root.ToJsonString();
        }

        var count = 0;
        foreach (var outbound in outbounds.OfType<JsonObject>())
        {
            var tag = outbound["tag"]?.GetValue<string>() ?? "";
            if (!tag.StartsWith(Global.ProxyTag, StringComparison.Ordinal) && !tag.StartsWith("fragment-", StringComparison.Ordinal)) continue;
            if (context.RunCoreType == ECoreType.sing_box)
            {
                if (outbound["detour"] is not null) continue;
                outbound["detour"] = Tag;
            }
            else
            {
                var stream = outbound["streamSettings"] as JsonObject ?? new JsonObject();
                var sockopt = stream["sockopt"] as JsonObject ?? new JsonObject();
                if (sockopt["dialerProxy"] is not null) continue;
                sockopt["dialerProxy"] = Tag;
                stream["sockopt"] = sockopt;
                outbound["streamSettings"] = stream;
            }
            count++;
        }
        if (count == 0) throw new InvalidOperationException("No terminal proxy outbound for entry hop");
        outbounds.Add(CreateSocksOutbound(context.RunCoreType, Tag, port));
        return root.ToJsonString();
    }
}
