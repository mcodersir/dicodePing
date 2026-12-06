using ServiceLib.Common;
using Xunit;

namespace ServiceLib.Tests;

public sealed class GpsLabPointsTests
{
    [Fact]
    public void OfflineMapKeepsLatitudeLongitudeEdgesAndDirection()
    {
        Assert.Equal(Point("90", "-180"), GpsLabPoint.FromMap(0, 0));
        Assert.Equal(Point("-90", "180"), GpsLabPoint.FromMap(1, 1));
        Assert.Equal(Point("۰", "۹۰"), GpsLabPoint.FromMap(0.75, 0.5));
        Assert.Equal((0.75, 0.5), Point("۰", "۹۰").Project());
        foreach (double x in new[] { double.NaN, double.PositiveInfinity, -0.01, 1.00001 })
            Assert.Null(GpsLabPoint.FromMap(x, 0.5));
        Assert.False(GpsLabPoint.TryParse("Infinity", "0", out _));
    }

    [Fact]
    public void FavoritesAndRecentsAreBoundedCanonicalIndependentAndDeletable()
    {
        var lab = new GpsLabPoints();
        for (int i = 0; i <= 10; i++)
        {
            var p = Point(i.ToString(System.Globalization.CultureInfo.InvariantCulture), "-0.000001");
            lab.ToggleFavorite(p);
            lab.RecordSuccessfulTest(p);
        }
        Assert.Equal(GpsLabPoints.Limit, lab.Favorites.Count);
        Assert.Equal(GpsLabPoints.Limit, lab.Recent.Count);
        var same = Point("۱۰", "۰");
        Assert.True(lab.IsFavorite(same));
        lab.ToggleFavorite(same);
        Assert.False(lab.IsFavorite(same));
        lab.RecordSuccessfulTest(same);
        var stored = lab.Serialize();
        var reopened = GpsLabPoints.Parse(stored);
        Assert.Equal(stored, reopened.Serialize());
        Assert.Equal(same, reopened.Recent[0]);
        reopened.ClearHistory();
        Assert.Empty(reopened.Recent);
        Assert.Equal(7, reopened.Favorites.Count);
    }

    [Fact]
    public void MalformedOrOversizedStorageCannotProduceCoordinates()
    {
        foreach (var input in new[] { "F NaN 0.00000\n", "R 1.00000 2.00000\n", "F 90.00001 0.00000\n",
            "F 1.00000 2.00000\nF 1.00000 2.00000\n", "F 1.00000 2.00000\n" + new string('x', 1024) })
        {
            var loaded = GpsLabPoints.Parse(input);
            Assert.Empty(loaded.Favorites);
            Assert.Empty(loaded.Recent);
        }
    }

    [Fact]
    public async Task DiskWorkCoalescesToOneLatestSnapshotWithoutParallelWrites()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = new List<string>();
        var persistence = new GpsLabPersistence(() => new(), points =>
        {
            writes.Add(points.Serialize());
            if (writes.Count != 1) return true;
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5), cancellation)) return false;
            return false; // The obsolete first write reports failure.
        });
        var one = new GpsLabPoints();
        one.ToggleFavorite(Point("1", "2"));
        var first = persistence.QueueSave(one);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation);
            var two = new GpsLabPoints();
            two.ToggleFavorite(Point("3", "4"));
            var replaced = persistence.QueueSave(two);
            var three = new GpsLabPoints();
            three.ToggleFavorite(Point("5", "6"));
            var latest = persistence.QueueSave(three);
            three.ToggleFavorite(Point("7", "8")); // Existing queued write owns an immutable snapshot.
            Assert.Equal(GpsLabPersistence.SaveResult.Superseded, await replaced.WaitAsync(TimeSpan.FromSeconds(5), cancellation));
            Assert.False(latest.IsCompleted);
            var newWindow = await persistence.LoadAsync(cancellation);
            Assert.Equal(Point("5", "6"), Assert.Single(newWindow.Favorites));
            release.Set();
            Assert.Equal(GpsLabPersistence.SaveResult.Failed, await first.WaitAsync(TimeSpan.FromSeconds(5), cancellation));
            Assert.Equal(GpsLabPersistence.SaveResult.Written, await latest.WaitAsync(TimeSpan.FromSeconds(5), cancellation));
            Assert.Equal(new[] { "F 1.00000 2.00000\n", "F 5.00000 6.00000\n" }, writes);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task CanceledWindowDoesNotAbortSharedReadAndLateReadCannotOverwriteNewerSnapshot()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var persistence = new GpsLabPersistence(() =>
        {
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(5), cancellation)) throw new IOException("Test timed out");
            var old = new GpsLabPoints();
            old.ToggleFavorite(Point("1", "2"));
            return old;
        }, _ => true);
        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var closed = persistence.LoadAsync(window.Token);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellation);
            var other = persistence.LoadAsync(cancellation);
            window.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => closed);
            var book = new GpsLabPoints();
            book.ToggleFavorite(Point("3", "4"));
            var queued = persistence.QueueSave(book);
            Assert.False(queued.IsCompleted);
            release.Set();
            Assert.Equal(Point("3", "4"), Assert.Single((await other.WaitAsync(TimeSpan.FromSeconds(5), cancellation)).Favorites));
            Assert.Equal(GpsLabPersistence.SaveResult.Written, await queued.WaitAsync(TimeSpan.FromSeconds(5), cancellation));
        }
        finally { release.Set(); }
    }

    private static GpsLabPoint Point(string lat, string lon)
    {
        Assert.True(GpsLabPoint.TryParse(lat, lon, out var point));
        return point;
    }
}
