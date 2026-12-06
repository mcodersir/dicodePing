using Xunit;

namespace ServiceLib.Tests;

public sealed class SessionTrafficTotalsTests
{
    private static ServerSpeedItem Sample(long session, long up, long down) =>
        new() { RuntimeSessionId = session, ProxyUp = up, ProxyDown = down, TotalUp = 1000, TotalDown = 5000 };

    [Fact]
    public void AccumulatesOnlyLiveDeltasAndDoesNotMutateProfileTotals()
    {
        var totals = new SessionTrafficTotals();
        Assert.True(totals.TryAdd(Sample(10, 4, 17)));
        var sample = Sample(10, 3, 10);
        Assert.True(totals.TryAdd(sample));
        Assert.Equal(7, sample.SessionUp);
        Assert.Equal(27, sample.SessionDown);
        Assert.Equal(1000, sample.TotalUp);
        Assert.Equal(5000, sample.TotalDown);
    }

    [Fact]
    public void NewSessionsResetAndLateOldCallbacksCannotRollBackTheCounter()
    {
        var totals = new SessionTrafficTotals();
        Assert.True(totals.TryAdd(Sample(3, 99, 99)));
        var sample = Sample(4, 6, 11);
        Assert.True(totals.TryAdd(sample));
        Assert.Equal(6, sample.SessionUp);
        Assert.Equal(11, sample.SessionDown);
        Assert.False(totals.TryAdd(Sample(3, 72, 81)));
        var next = Sample(4, 1, 2);
        Assert.True(totals.TryAdd(next));
        Assert.Equal(7, next.SessionUp);
        Assert.Equal(13, next.SessionDown);
    }

    [Fact]
    public void UnknownSessionsNegativeDeltasAndOverflowCannotCorruptDisplayedTotals()
    {
        var totals = new SessionTrafficTotals();
        Assert.False(totals.TryAdd(Sample(-1, 1, 1)));
        Assert.True(totals.TryAdd(Sample(0, long.MaxValue - 1, 3)));
        var sample = Sample(0, 9, -1);
        Assert.True(totals.TryAdd(sample));
        Assert.Equal(long.MaxValue, sample.SessionUp);
        Assert.Equal(3, sample.SessionDown);
    }
}
