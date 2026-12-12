namespace ServiceLib.Handler;

public static class CoreRuntimeVersion
{
    public static SemanticVersion Parse(ECoreType type, string? output)
    {
        var pattern = type switch
        {
            ECoreType.mihomo => @"(?i)mihomo(?:\s+meta)?\s+v?(\d+\.\d+\.\d+(?:-[\w.]+)?)",
            ECoreType.sing_box => @"(?i)sing-box\s+version\s+v?(\d+\.\d+\.\d+(?:-[\w.]+)?)",
            ECoreType.usque => @"(?i)(?:usque(?:\s+version)?\s+)?v?(\d+\.\d+\.\d+(?:-[\w.]+)?)",
            ECoreType.aether => @"(?i)(?:aether(?:\s+version)?\s+)?v?(\d+\.\d+(?:\.\d+)?(?:-[\w.]+)?)",
            _ => @"(?i)(?:xray|v2ray)\s+v?(\d+\.\d+\.\d+(?:-[\w.]+)?)"
        };
        var match = Regex.Match(output ?? string.Empty, pattern);
        if (!match.Success && type is ECoreType.usque or ECoreType.aether)
        {
            match = Regex.Match(output ?? string.Empty, @"(?i)(?<!go)(?:^|[\s:])v?(\d+\.\d+(?:\.\d+)?(?:-[\w.]+)?)");
        }
        return new SemanticVersion(match.Success ? match.Groups[1].Value : string.Empty);
    }
}
