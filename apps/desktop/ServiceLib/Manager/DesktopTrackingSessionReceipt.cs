namespace ServiceLib.Manager;

/// <summary>What the app emitted for a ready, owned primary, not a traffic test.</summary>
public enum DesktopTrackingConfiguration { Unknown, NotRequested, AllFamiliesExcepted, RuleIncluded }

internal sealed record DesktopTrackingSessionReceipt<TOwner>(
    TOwner Owner, long Session, DesktopTrackingConfiguration Configuration) where TOwner : class
{
    internal DesktopTrackingConfiguration Read(TOwner? owner, long session, bool ready) =>
        ready && session == Session && ReferenceEquals(owner, Owner) ? Configuration : DesktopTrackingConfiguration.Unknown;
}
