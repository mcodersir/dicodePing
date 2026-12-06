namespace ServiceLib.Manager;

// This veto is deliberately separate from a staged configuration match. Only a
// previously selected, ready-primary retry can supply it. It is not a rollback
// mechanism for driver, helper or filesystem work already in progress.
internal sealed class DesktopRecoveryStartFence(Func<bool> currentReceipt, Func<bool> currentIntentAndSelection)
{
    internal sealed class Obsolete : Exception;

    internal bool IsCurrent() => currentIntentAndSelection();

    // The lifecycle caller supplies the new primary identity. Selection and
    // intent remain live checks because the user can change them while waiting.
    internal async Task<bool> TryApplyProxyAsync(Func<bool> ownsPrimary, Func<Func<bool>, Task<bool>> apply)
    {
        bool Current() => IsCurrent() && ownsPrimary();
        if (!Current()) return false;
        return await apply(Current) && Current();
    }

    internal void CheckBeforeRetiringPrimary()
    {
        if (!IsCurrent() || !currentReceipt()) throw new Obsolete();
    }

    internal void CheckAfterRetiringPrimary()
    {
        if (!IsCurrent()) throw new Obsolete();
    }
}
