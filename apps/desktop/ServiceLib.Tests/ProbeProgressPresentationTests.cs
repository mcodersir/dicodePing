using System.ComponentModel;
using Xunit;

namespace ServiceLib.Tests;

public class ProbeProgressPresentationTests
{
    [Fact]
    public void FullRunHidesProgressWithoutMarkingBackgroundCleanupFinished()
    {
        var run = new ProbeRunModel { Total = 2 };
        var visibilityChanges = 0;
        ((INotifyPropertyChanged)run).PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(ProbeRunModel.ShowProgress)) visibilityChanges++;
        };

        Assert.True(run.ShowProgress);
        run.Complete("one");
        run.Complete("one");
        Assert.True(run.ShowProgress);
        run.Complete("two");
        Assert.False(run.ShowProgress);
        Assert.True(run.IsRunning);
        Assert.Equal(100, run.Percent);
        Assert.Equal(2, visibilityChanges);
    }

    [Fact]
    public void CancelledAndEmptyRunsDoNotLeaveAProgressCard()
    {
        var run = new ProbeRunModel { Total = 3 };
        run.Complete("one");
        Assert.True(run.ShowProgress);
        run.IsRunning = false;
        Assert.False(run.ShowProgress);
        Assert.False(new ProbeRunModel { Total = 0 }.ShowProgress);
    }
}
