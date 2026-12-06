namespace ServiceLib.Models.Configs;

/// <summary>
/// Process-local selection observation, not a profile edit revision or a
/// connection/restart permit. Call IsCurrent with the current live Config,
/// not a captured Config, to reject a wholesale configuration replacement.
/// </summary>
internal readonly struct DesktopActiveSelection(Config owner, string indexId, long revision)
{
    internal string IndexId { get; } = indexId;
    internal long Revision { get; } = revision;

    internal bool IsCurrent(Config? live)
    {
        if (live is null || !ReferenceEquals(owner, live)) return false;
        var current = live.ReadActiveSelection();
        return Revision == current.Revision && string.Equals(IndexId, current.IndexId, StringComparison.Ordinal);
    }
}
