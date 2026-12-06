using ServiceLib.Helper;

namespace ServiceLib.Services;

public enum DesktopIranSavedSelection
{
    Unavailable,
    NoUniqueSelection,
    NoUnconditionalRegionalDirectEntries,
    PartialRegionalDirectEntries,
    RegionalDirectEntries,
}

// Read-only inspection of saved policy, not the running core or its geodata.
public static class DesktopIranRoutingSavedPolicy
{
    private const int MaxRulesetCharacters = 128 * 1024;
    private const int MaxRules = 512;

    public static async Task<DesktopIranSavedSelection> ReadAsync()
    {
        try
        {
            // ConfigHandler.GetDefaultRouting() can set a fallback default.
            // This entry point must not choose, change, reload or apply a selection.
            var rows = await SQLiteHelper.Instance.TableAsync<RoutingItem>()
                .Where(row => row.IsActive).Take(2).ToListAsync().ConfigureAwait(false);
            return Inspect(rows);
        }
        catch (Exception ex) when (ex is SQLite.SQLiteException or IOException or
                                   UnauthorizedAccessException or InvalidOperationException)
        {
            return DesktopIranSavedSelection.Unavailable;
        }
    }

    internal static DesktopIranSavedSelection Inspect(IReadOnlyList<RoutingItem> active)
    {
        if (active.Count != 1 || !active[0].IsActive || !active[0].Enabled)
            return DesktopIranSavedSelection.NoUniqueSelection;
        var json = active[0].RuleSet;
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxRulesetCharacters)
            return DesktopIranSavedSelection.Unavailable;
        var rules = JsonUtils.Deserialize<List<RulesItem?>>(json);
        if (rules is null || rules.Count > MaxRules)
            return DesktopIranSavedSelection.Unavailable;

        var exactSuffix = false;
        var site = false;
        var ip = false;
        foreach (var row in rules)
        {
            if (row is not { Enabled: true, OutboundTag: Global.DirectTag } ||
                row.RuleType is not (null or ERuleType.ALL or ERuleType.Routing) ||
                !string.IsNullOrEmpty(row.Port) || !string.IsNullOrEmpty(row.Network) ||
                row.Process is { Count: > 0 } || row.Protocol is { Count: > 0 } || row.InboundTag is { Count: > 0 })
                continue;
            exactSuffix |= row.Domain?.Contains("domain:ir", StringComparer.Ordinal) == true;
            site |= row.Domain?.Contains("geosite:category-ir", StringComparer.Ordinal) == true;
            ip |= row.Ip?.Contains("geoip:ir", StringComparer.Ordinal) == true;
        }

        return exactSuffix && site && ip ? DesktopIranSavedSelection.RegionalDirectEntries :
            exactSuffix || site || ip ? DesktopIranSavedSelection.PartialRegionalDirectEntries :
            DesktopIranSavedSelection.NoUnconditionalRegionalDirectEntries;
    }
}
