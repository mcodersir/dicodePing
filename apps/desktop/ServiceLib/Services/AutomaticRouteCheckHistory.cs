namespace ServiceLib.Services;

/// <summary>Outcome of the optional route check, not overall connection health.</summary>
public enum AutomaticRouteCheckStatus { NoActiveConnection, NoCompletedCheck, Replied, NoResult, Cancelled, Error }

/// <summary>One process-local result. Session/attempt IDs are only equality guards, never displayed or exported.</summary>
internal sealed class AutomaticRouteCheckHistory
{
    internal readonly record struct Attempt(long Session, long Sequence);
    private readonly object _sync = new();
    private readonly record struct Entry(long Session, long Sequence, bool Pending, AutomaticRouteCheckStatus Result);
    private Entry _entry = new(0, 0, false, AutomaticRouteCheckStatus.NoCompletedCheck);

    internal Attempt? Begin(ConnectionHealthTrigger trigger, bool running, long session)
    {
        if (trigger != ConnectionHealthTrigger.AutoCheck || !running || session <= 0) return null;
        lock (_sync)
        {
            if (session < _entry.Session) return null;
            var result = session == _entry.Session ? _entry.Result : AutomaticRouteCheckStatus.NoCompletedCheck;
            _entry = new Entry(session, _entry.Sequence + 1, true, result);
            return new Attempt(session, _entry.Sequence);
        }
    }

    internal void Complete(Attempt? attempt, bool running, long activeSession, ConnectionHealthOutcome outcome)
    {
        if (attempt is not { } ticket || !running || activeSession != ticket.Session) return;
        var result = outcome switch
        {
            ConnectionHealthOutcome.Passed => AutomaticRouteCheckStatus.Replied,
            ConnectionHealthOutcome.NoResult => AutomaticRouteCheckStatus.NoResult,
            ConnectionHealthOutcome.Cancelled => AutomaticRouteCheckStatus.Cancelled,
            ConnectionHealthOutcome.Error => AutomaticRouteCheckStatus.Error,
            _ => AutomaticRouteCheckStatus.NoCompletedCheck,
        };
        if (result == AutomaticRouteCheckStatus.NoCompletedCheck) return;
        lock (_sync)
        {
            if (!_entry.Pending || ticket.Session != _entry.Session || ticket.Sequence != _entry.Sequence) return;
            _entry = _entry with { Pending = false, Result = result };
        }
    }

    internal AutomaticRouteCheckStatus Read(bool running, long activeSession)
    {
        if (!running) return AutomaticRouteCheckStatus.NoActiveConnection;
        lock (_sync)
            return activeSession == _entry.Session ? _entry.Result : AutomaticRouteCheckStatus.NoCompletedCheck;
    }
}
