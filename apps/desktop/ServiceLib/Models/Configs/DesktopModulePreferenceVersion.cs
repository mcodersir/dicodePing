namespace ServiceLib.Models.Configs;

/// <summary>In-process identity of a saved state, including changes back to the same values.</summary>
[Serializable]
public sealed class DesktopModulePreferenceVersion
{
    internal DesktopModulePreferenceVersion(DesktopSmartEnginePreferences values, int managedFilterExceptions = 0)
    {
        Values = values;
        ManagedFilterExceptions = managedFilterExceptions;
    }

    public int ManagedFilterExceptions { get; }

    public DesktopSmartEnginePreferences Values { get; }
}
