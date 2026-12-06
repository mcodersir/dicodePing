namespace ServiceLib.Manager;

internal enum DesktopCoreExitKind
{
    ReadyPrimary,
    StartingPrimary,
    Bridge,
    StalePrimary,
    DuplicatePrimary,
}

// Negative-only evidence, not permission to start anything. Bind the actual
// process object and optionally retain the original app selection without
// implying that TUN or any other unsupported route has a byte proof.
internal sealed record DesktopReadyPrimaryExit<TOwner>(
    TOwner Owner, long Session, DesktopPreparedPrimaryConfig? PreparedConfig = null,
    DesktopActiveSelection? OriginalSelection = null) where TOwner : class
{
    internal DesktopActiveSelection? SelectedProfile => OriginalSelection ?? PreparedConfig?.Selection;
}

internal readonly record struct DesktopCoreExitObservation<TOwner>(
    DesktopCoreExitKind Kind, DesktopReadyPrimaryExit<TOwner>? ReadyPrimary = null) where TOwner : class
{
    public static DesktopCoreExitObservation<TOwner> Bridge => new(DesktopCoreExitKind.Bridge);
}

internal sealed class DesktopCoreExitEvidence<TOwner> where TOwner : class
{
    private readonly object _gate = new();
    private TOwner? _primary;
    private long? _readySession;
    private bool _exitObserved;
    private DesktopPrimaryLifecycle _localSnapshot;
    private DesktopPreparedPrimaryConfig? _prepared;
    private DesktopActiveSelection? _originalSelection;
    private DesktopReadyPrimaryExit<TOwner>? _issuedReceipt;

    public void BeginPrimary(TOwner owner)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_primary, owner)) return;
            _primary = owner;
            _localSnapshot = DesktopPrimaryLifecycle.Starting;
            _readySession = null;
            _prepared = null;
            _originalSelection = null;
            _issuedReceipt = null;
            _exitObserved = false;
        }
    }

    public bool MarkReady(TOwner owner, long session, bool chainRunning,
        DesktopPreparedPrimaryConfig? prepared = null, DesktopActiveSelection? originalSelection = null)
    {
        lock (_gate)
        {
            if (!chainRunning || session <= 0 || !ReferenceEquals(_primary, owner) || _exitObserved) return false;
            if (_readySession is not null) return _readySession == session;
            _readySession = session;
            _localSnapshot = DesktopPrimaryLifecycle.ReadyPointReached;
            _prepared = prepared;
            _originalSelection = originalSelection;
            return true;
        }
    }

    public DesktopCoreExitObservation<TOwner> ObservePrimaryExit(TOwner owner, long session)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_primary, owner) || (_readySession is { } readySession && readySession != session))
                return new(DesktopCoreExitKind.StalePrimary);
            if (_exitObserved) return new(DesktopCoreExitKind.DuplicatePrimary);

            _exitObserved = true;
            var prepared = _prepared;
            var originalSelection = _originalSelection;
            _prepared = null;
            _originalSelection = null;
            if (_readySession is not { } acceptedSession)
            {
                _localSnapshot = DesktopPrimaryLifecycle.ObservedExitBeforeReady;
                return new(DesktopCoreExitKind.StartingPrimary);
            }
            _localSnapshot = DesktopPrimaryLifecycle.ObservedExitAfterReady;
            _issuedReceipt = new(owner, acceptedSession, prepared, originalSelection);
            return new(DesktopCoreExitKind.ReadyPrimary, _issuedReceipt);
        }
    }

    internal bool IsCurrentReadyExit(DesktopReadyPrimaryExit<TOwner> receipt)
    {
        lock (_gate) return ReferenceEquals(_issuedReceipt, receipt);
    }

    internal DesktopPrimaryLifecycle ReadLocalLifecycle()
    {
        lock (_gate) return _localSnapshot;
    }

    public void RetirePrimary()
    {
        lock (_gate)
        {
            _primary = null;
            // Keep the last observed unexpected exit until the next real attempt.
            // Retiring a primary is not itself proof of a fault.
            if (_localSnapshot is DesktopPrimaryLifecycle.Starting or DesktopPrimaryLifecycle.ReadyPointReached)
                _localSnapshot = DesktopPrimaryLifecycle.NoActiveObservation;
            _readySession = null;
            _prepared = null;
            _originalSelection = null;
            _issuedReceipt = null;
            _exitObserved = false;
        }
    }
}
