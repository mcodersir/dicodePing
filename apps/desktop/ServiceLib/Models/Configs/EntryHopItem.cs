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
    public string MasqueSni { get; set; } = "chatgpt.com";
    public string Ipv6Mode { get; set; } = "auto";
    public bool Applies(ProfileItem node) => Enabled
        && node.ConfigType != EConfigType.Custom
        && !(node.ConfigType == EConfigType.SOCKS && node.GetProtocolExtra().FoxAccountId.IsNotEmpty())
        && (ProfileId.IsNotEmpty() ? node.IndexId == ProfileId
            : SubscriptionId.IsNotEmpty() ? node.Subid == SubscriptionId : true);
}
