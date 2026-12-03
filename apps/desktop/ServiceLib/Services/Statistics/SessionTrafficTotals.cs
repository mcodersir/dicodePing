namespace ServiceLib.Services.Statistics;

/// <summary>Accumulates the core's existing KiB deltas within its current runtime session.</summary>
public sealed class SessionTrafficTotals
{
    private readonly Lock _gate = new();
    private long _session = -1;
    private long _up;
    private long _down;

    public bool TryAdd(ServerSpeedItem sample)
    {
        lock (_gate)
        {
            if (sample.RuntimeSessionId < 0 || sample.RuntimeSessionId < _session)
                return false;

            if (_session != sample.RuntimeSessionId)
            {
                _session = sample.RuntimeSessionId;
                _up = _down = 0;
            }

            _up = SaturatingAdd(_up, sample.ProxyUp);
            _down = SaturatingAdd(_down, sample.ProxyDown);
            sample.SessionUp = _up;
            sample.SessionDown = _down;
            return true;
        }
    }

    private static long SaturatingAdd(long total, long delta) =>
        delta <= 0 ? total : delta > long.MaxValue - total ? long.MaxValue : total + delta;
}
