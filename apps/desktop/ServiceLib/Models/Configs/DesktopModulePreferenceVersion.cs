namespace ServiceLib.Models.Configs;

/// <summary>In-process identity of a saved state, including changes back to the same values.</summary>
[Serializable]
public sealed class DesktopModulePreferenceVersion
{
    internal DesktopModulePreferenceVersion(DesktopSmartEnginePreferences values) => Values = values;

    public DesktopSmartEnginePreferences Values { get; }
}
