namespace ServiceLib.Models.Configs;

public class EntryHopItem
{
    public bool Enabled { get; set; }
    public string Kind { get; set; } = "aether";
    public string ProfileId { get; set; } = "";
    public string SubscriptionId { get; set; } = "";
    public string Policy { get; set; } = "first";
    public int Port { get; set; } = 61080;
    public string LastTransport { get; set; } = "";
    public string NetworkKey { get; set; } = "";
    public int ConsecutiveFailures { get; set; }
    public int RescanAfterFailures { get; set; } = 3;
    public string TransportPreference { get; set; } = "auto";
    public string ScanMode { get; set; } = "balanced";
    public string ObfuscationMode { get; set; } = "default";
    public string NoizeProfile { get; set; } = "firewall";
    public string HandshakeVia { get; set; } = "";
    public string Nat64Spec { get; set; } = "auto";
    public string OpenerMode { get; set; } = "auto";
    public bool EnableTlsVerify { get; set; }
    public string PsiphonMode { get; set; } = "auto";
    public string MasqueSni { get; set; } = "android.chat.openai.com,chatgpt.com,grok.com,openai.com";
    public string Ipv6Mode { get; set; } = "auto";
    public string ChainRole { get; set; } = "entry";

    [JsonIgnore]
    public string NormalizedChainRole => ChainRole?.Trim().ToLowerInvariant() switch
    {
        "exit" => "exit",
        "standalone" => "standalone",
        _ => "entry",
    };

    public static ProfileItem CreateStandaloneProfile(EntryHopItem item) => new()
    {
        IndexId = EntryHopConfiguration.StandaloneNodeId,
        ConfigType = EConfigType.SOCKS,
        Address = Global.Loopback,
        Port = item.Port is >= 1024 and <= 65535 ? item.Port : 61080,
        Remarks = "WARP / EntryHop",
    };

    public bool Applies(ProfileItem node)
    {
        if (!Enabled) return false;
        if (EntryHopConfiguration.IsStandaloneNode(node)) return true;
        if (node.ConfigType == EConfigType.Custom) return false;
        if (node.ConfigType == EConfigType.SOCKS && node.GetProtocolExtra().FoxAccountId.IsNotEmpty())
            return NormalizedChainRole == "exit";
        if (NormalizedChainRole == "standalone") return true;
        return ProfileId.IsNotEmpty()
            ? node.IndexId == ProfileId
            : SubscriptionId.IsNotEmpty() ? node.Subid == SubscriptionId : true;
    }
}
