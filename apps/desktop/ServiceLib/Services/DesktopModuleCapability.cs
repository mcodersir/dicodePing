namespace ServiceLib.Services;

public enum DesktopConnectionModule { Advertising, Tracking, RouteCheck, Udp443 }
public enum DesktopModuleCompatibility { Supported, NoSelection, ImportedJson, ComplexRoute, OtherCore, UnknownContext, AlreadyEnforced }

/// <summary>Compatibility of the selected next route, never proof of effective runtime policy.</summary>
public readonly record struct DesktopModuleCapability(
    EConfigType? ProfileType, ECoreType? Core, bool Tun, bool UsesFullTemplate, bool Unknown = false)
{
    public DesktopModuleCompatibility Evaluate(DesktopConnectionModule module)
    {
        if (Unknown) return DesktopModuleCompatibility.UnknownContext;
        if (ProfileType is null) return DesktopModuleCompatibility.NoSelection;
        if (ProfileType is EConfigType.Custom or EConfigType.Outbound || UsesFullTemplate)
            return DesktopModuleCompatibility.ImportedJson;
        if (ProfileType is EConfigType.ProxyChain or EConfigType.PolicyGroup)
            return DesktopModuleCompatibility.ComplexRoute;
        if (!(Core switch
        {
            ECoreType.Xray => Global.XraySupportConfigType.Contains(ProfileType.Value),
            ECoreType.sing_box => Global.SingboxSupportConfigType.Contains(ProfileType.Value),
            _ => false,
        })) return DesktopModuleCompatibility.OtherCore;
        return module == DesktopConnectionModule.Udp443 && Tun
            ? DesktopModuleCompatibility.AlreadyEnforced
            : DesktopModuleCompatibility.Supported;
    }
}
