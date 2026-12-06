namespace ServiceLib.Services.CoreConfig;

// An observation of serialized output, not proof of process start, policy effectiveness or traffic.
internal readonly record struct DesktopManualRoutingGeneration(
    int ConsideredRows, int IncludedRows, int OmittedRows, int OutputRules);

internal sealed class DesktopManualRoutingGenerationBuilder<TRule> where TRule : class
{
    private const int MaxRows = 256;
    private const int MaxRules = 512;
    private const int MaxConfigCharacters = 1024 * 1024;
    private readonly HashSet<RulesItem> _considered = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TRule, RulesItem> _emissions = new(ReferenceEqualityComparer.Instance);
    private bool _beyondLimits;
    private bool _sourceRead;

    // In particular, process rules and custom/generated rule overlays are not qualified here.
    internal static bool Supports(CoreConfigContext context, ECoreType expectedCore) =>
        context.RunCoreType == expectedCore && !context.IsTunEnabled && context.RoutingItem != null &&
        (expectedCore != ECoreType.sing_box || string.IsNullOrEmpty(context.RoutingItem.CustomRulesetPath4Singbox)) &&
        !context.Node.ConfigType.IsComplexType() && !context.UseEntryHop &&
        context.FullConfigTemplate is not { Enabled: true } &&
        context.CustomOutboundMap.Count == 0 && context.CustomOutboundContent.Count == 0 &&
        context.EchOutbounds.Count == 0;

    // Only the normal routing loop calls this; DNS-only and disabled rows never enter it.
    internal void Record(RulesItem source, List<TRule> rules, int before)
    {
        if (_beyondLimits || source.Process is { Count: > 0 })
        {
            return;
        }
        if (_considered.Count >= MaxRows && !_considered.Contains(source) ||
            before < 0 || before > rules.Count || rules.Count > MaxRules)
        {
            _beyondLimits = true;
            return;
        }
        _considered.Add(source);
        for (var i = before; i < rules.Count; i++)
        {
            _emissions.TryAdd(rules[i], source);
        }
    }

    internal void ConfirmSourceRead() => _sourceRead = true;

    internal DesktopManualRoutingGeneration? Finish(List<TRule> current, string json, string routeProperty)
    {
        if (!_sourceRead || _beyondLimits || current.Count > MaxRules || json.Length > MaxConfigCharacters)
        {
            return null;
        }
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root ||
                root[routeProperty] is not JsonObject route ||
                route["rules"] is not JsonArray output || output.Count != current.Count)
            {
                return null;
            }

            var included = new HashSet<RulesItem>(ReferenceEqualityComparer.Instance);
            var count = 0;
            for (var i = 0; i < current.Count; i++)
            {
                if (!_emissions.TryGetValue(current[i], out var owner))
                {
                    continue;
                }
                if (!JsonNode.DeepEquals(JsonNode.Parse(JsonUtils.Serialize(current[i])), output[i]))
                {
                    return null;
                }
                included.Add(owner);
                count++;
            }

            return new(_considered.Count, included.Count, _considered.Count - included.Count, count);
        }
        catch (System.Text.Json.JsonException)
        {
            // Diagnostics do not change whether configuration generation succeeds.
            return null;
        }
    }
}
