namespace ServiceLib.Manager;

// This veto is deliberately separate from a staged configuration match. Only a
// previously selected, ready-primary retry can supply it. It is not a rollback
// mechanism for driver, helper or filesystem work already in progress.
internal sealed class DesktopRecoveryStartFence(Func<bool> currentReceipt, Func<bool> currentIntentAndSelection)
{
    internal sealed class Obsolete : Exception;

    internal bool IsCurrent() => currentIntentAndSelection();

    internal void CheckBeforeRetiringPrimary()
    {
        if (!IsCurrent() || !currentReceipt()) throw new Obsolete();
    }

    internal void CheckAfterRetiringPrimary()
    {
        if (!IsCurrent()) throw new Obsolete();
    }
}
