using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ServiceLib.Services;

internal enum ConnectionHealthTrigger { Manual, AutoCheck }
internal enum ConnectionHealthStage { Availability, ProxiedHttp, ExitLookup }
internal enum ConnectionHealthRoute { Inactive, Standard, FoxUnspecified, FoxDirect, FoxViaWarp }
internal enum ConnectionHealthOutcome { NotConnected, Passed, NoResult, SessionChanged, Cancelled, Error }

/// <summary>Session-memory only, with no free text or probe response data retained.</summary>
internal static class ConnectionHealthDiagnostics
{
    private const int Capacity = 64;
    private static readonly Queue<Entry> Recent = new(Capacity);
    private static readonly object Sync = new();
    private readonly record struct Entry(ConnectionHealthTrigger Trigger, ConnectionHealthStage Stage, ConnectionHealthRoute Route,
        ConnectionHealthOutcome Outcome, long ElapsedMs);

    internal static ConnectionHealthRoute ClassifyRoute(bool fox, string? foxRoute) => (fox, foxRoute) switch
    {
        (false, _) => ConnectionHealthRoute.Standard,
        (true, "fox-direct") => ConnectionHealthRoute.FoxDirect,
        (true, "fox-via-warp") => ConnectionHealthRoute.FoxViaWarp,
        _ => ConnectionHealthRoute.FoxUnspecified,
    };

    internal static async Task<T> ObserveAsync<T>(ConnectionHealthTrigger trigger, ConnectionHealthStage stage, ConnectionHealthRoute route,
        Func<Task<T>> run, Func<T, bool> passed)
    {
        var started = Stopwatch.GetTimestamp();
        var outcome = ConnectionHealthOutcome.Error;
        try
        {
            var result = await run();
            outcome = passed(result) ? ConnectionHealthOutcome.Passed : ConnectionHealthOutcome.NoResult;
            return result;
        }
        catch (OperationCanceledException)
        {
            outcome = ConnectionHealthOutcome.Cancelled;
            throw;
        }
        finally
        {
            Record(trigger, stage, route, outcome, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    internal static void Record(ConnectionHealthTrigger trigger, ConnectionHealthStage stage, ConnectionHealthRoute route,
        ConnectionHealthOutcome outcome, long elapsedMs)
    {
        if (!Enum.IsDefined(trigger) || !Enum.IsDefined(stage) || !Enum.IsDefined(route) || !Enum.IsDefined(outcome)) return;
        lock (Sync)
        {
            if (Recent.Count == Capacity) Recent.Dequeue();
            Recent.Enqueue(new Entry(trigger, stage, route, outcome, Math.Clamp(elapsedMs, 0, 60_000)));
        }
    }

    internal static string Snapshot()
    {
        Entry[] rows;
        lock (Sync) rows = Recent.ToArray();
        var data = new StringBuilder("trigger\tstage\troute\toutcome\telapsed_ms\n");
        foreach (var row in rows)
            data.Append(row.Trigger).Append('\t').Append(row.Stage).Append('\t').Append(row.Route).Append('\t').Append(row.Outcome)
                .Append('\t').Append(row.ElapsedMs.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return data.ToString();
    }
}
