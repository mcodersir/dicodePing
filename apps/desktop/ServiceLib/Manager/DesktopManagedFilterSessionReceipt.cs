namespace ServiceLib.Manager;

/// <summary>What the app emitted for a ready, owned primary, not a traffic test.</summary>
public enum DesktopManagedFilterConfiguration { Unknown, NotRequested, AllFamiliesExcepted, RuleIncluded }

public readonly record struct DesktopManagedFilterStartupState(
    DesktopManagedFilterConfiguration Advertising, DesktopManagedFilterConfiguration Tracking,
    DesktopManagedFilterConfiguration Udp443)
{
    internal bool IsKnown => Advertising != DesktopManagedFilterConfiguration.Unknown ||
        Tracking != DesktopManagedFilterConfiguration.Unknown ||
        Udp443 != DesktopManagedFilterConfiguration.Unknown;
}

internal sealed record DesktopManagedFilterSessionReceipt<TOwner>(
    TOwner Owner, long Session, DesktopManagedFilterStartupState Configuration) where TOwner : class
{
    internal DesktopManagedFilterStartupState Read(TOwner? owner, long session, bool ready) =>
        ready && session == Session && ReferenceEquals(owner, Owner) ? Configuration : default;
}
