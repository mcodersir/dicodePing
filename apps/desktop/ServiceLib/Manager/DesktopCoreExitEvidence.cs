namespace ServiceLib.Manager;

internal enum DesktopCoreExitKind
{
    ReadyPrimary,
    StartingPrimary,
    Bridge,
    StalePrimary,
    DuplicatePrimary,
}

// A receipt is diagnostic evidence, not permission to start anything. It refers
// to the actual process object, never a PID, the UI selection, or a profile ID.
internal sealed record DesktopReadyPrimaryExit<TOwner>(TOwner Owner, long Session, DesktopPreparedPrimaryConfig? PreparedConfig = null) where TOwner : class;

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
    private DesktopPreparedPrimaryConfig? _prepared;
    private DesktopReadyPrimaryExit<TOwner>? _issuedReceipt;

    public void BeginPrimary(TOwner owner)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_primary, owner)) return;
            _primary = owner;
            _readySession = null;
            _prepared = null;
            _issuedReceipt = null;
            _exitObserved = false;
        }
    }

    public bool MarkReady(TOwner owner, long session, bool chainRunning, DesktopPreparedPrimaryConfig? prepared = null)
    {
        lock (_gate)
        {
            if (!chainRunning || session <= 0 || !ReferenceEquals(_primary, owner) || _exitObserved) return false;
            if (_readySession is not null) return _readySession == session;
            _readySession = session;
            _prepared = prepared;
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
            _prepared = null;
            if (_readySession is not { } acceptedSession) return new(DesktopCoreExitKind.StartingPrimary);
            _issuedReceipt = new(owner, acceptedSession, prepared);
            return new(DesktopCoreExitKind.ReadyPrimary, _issuedReceipt);
        }
    }

    internal bool IsCurrentReadyExit(DesktopReadyPrimaryExit<TOwner> receipt)
    {
        lock (_gate) return ReferenceEquals(_issuedReceipt, receipt);
    }

    public void RetirePrimary()
    {
        lock (_gate)
        {
            _primary = null;
            _readySession = null;
            _prepared = null;
            _issuedReceipt = null;
            _exitObserved = false;
        }
    }
}
