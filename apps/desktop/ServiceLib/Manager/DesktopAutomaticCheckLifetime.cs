namespace ServiceLib.Manager;

// This owns only the optional checks. Neither admission nor retirement controls the core.
internal sealed class DesktopAutomaticCheckLifetime<TOwner> where TOwner : class
{
    internal sealed class Lease(long session, TOwner primary, TOwner? bridge, TOwner? fox)
    {
        private CancellationTokenSource? _source;
        private bool _retired;
        internal long Session { get; } = session;

        internal CancellationToken Token
        {
            get
            {
                lock (this)
                    return _retired ? new CancellationToken(canceled: true) : (_source ??= new()).Token;
            }
        }

        internal bool Includes(TOwner owner) =>
            ReferenceEquals(primary, owner) || ReferenceEquals(bridge, owner) || ReferenceEquals(fox, owner);

        // Only a token is exposed (no native WaitHandle or timer is allocated). Leave the
        // managed source to collection so a racing reader can still link its old token.
        internal async Task CancelAsync()
        {
            CancellationTokenSource? source;
            lock (this)
            {
                _retired = true;
                source = _source;
                _source = null;
            }
            if (source is null) return;
            try { await source.CancelAsync().ConfigureAwait(false); }
            catch (AggregateException) { /* A callback must not delay or prevent core cleanup. */ }
        }
    }

    private Lease? _active;

    internal Lease Publish(long session, TOwner primary, TOwner? bridge, TOwner? fox)
    {
        var next = new Lease(session, primary, bridge, fox);
        var previous = Interlocked.Exchange(ref _active, next);
        if (previous is not null) _ = previous.CancelAsync();
        return next;
    }

    internal Lease? Read() => Volatile.Read(ref _active);
    internal bool IsCurrent(Lease lease) => ReferenceEquals(Read(), lease);

    internal void Retire()
    {
        var previous = Interlocked.Exchange(ref _active, null);
        if (previous is not null) _ = previous.CancelAsync();
    }

    internal void Retire(Lease lease)
    {
        if (ReferenceEquals(Interlocked.CompareExchange(ref _active, null, lease), lease))
            _ = lease.CancelAsync();
    }

    internal void RetireOwner(TOwner owner)
    {
        if (Read() is { } lease && lease.Includes(owner)) Retire(lease);
    }
}
