using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class AutomaticRouteCheckHistoryTests
{
    [Fact]
    public void ManualAndInactiveAttemptsDoNotAffectTheAutomaticResult()
    {
        var history = new AutomaticRouteCheckHistory();
        var ticket = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 1);
        Assert.NotNull(ticket);
        Assert.Equal(AutomaticRouteCheckStatus.NoCompletedCheck, history.Read(true, 1));
        var manual = history.Begin(ConnectionHealthTrigger.Manual, true, 1);
        Assert.Null(manual);
        history.Complete(manual, true, 1, ConnectionHealthOutcome.Error);
        history.Complete(ticket, true, 1, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.Replied, history.Read(true, 1));
        Assert.Null(history.Begin(ConnectionHealthTrigger.AutoCheck, false, 1));
        Assert.Equal(AutomaticRouteCheckStatus.NoActiveConnection, history.Read(false, 1));
    }

    [Fact]
    public void ANewSessionNeverInheritsOrIsReplacedByOldResults()
    {
        var history = new AutomaticRouteCheckHistory();
        var previous = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 7);
        history.Complete(previous, true, 7, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.Replied, history.Read(true, 7));
        Assert.Equal(AutomaticRouteCheckStatus.NoCompletedCheck, history.Read(true, 8));
        var latest = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 8);
        Assert.NotNull(latest);
        Assert.Null(history.Begin(ConnectionHealthTrigger.AutoCheck, true, 7));
        history.Complete(previous, true, 8, ConnectionHealthOutcome.Passed);
        history.Complete(previous, true, 7, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.NoCompletedCheck, history.Read(true, 8));
        history.Complete(latest, true, 8, ConnectionHealthOutcome.NoResult);
        Assert.Equal(AutomaticRouteCheckStatus.NoResult, history.Read(true, 8));
    }

    [Fact]
    public void OnlyTheLatestAttemptCanCompleteOnceAndStopSuppressesItsOutcome()
    {
        var history = new AutomaticRouteCheckHistory();
        var first = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 12);
        var latest = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 12);
        history.Complete(first, true, 12, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.NoCompletedCheck, history.Read(true, 12));
        history.Complete(latest, true, 12, ConnectionHealthOutcome.Cancelled);
        history.Complete(latest, true, 12, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.Cancelled, history.Read(true, 12));

        var stopped = history.Begin(ConnectionHealthTrigger.AutoCheck, true, 12);
        history.Complete(stopped, false, 12, ConnectionHealthOutcome.Passed);
        Assert.Equal(AutomaticRouteCheckStatus.NoActiveConnection, history.Read(false, 12));
        Assert.Equal(AutomaticRouteCheckStatus.NoCompletedCheck, history.Read(true, 13));
    }
}
