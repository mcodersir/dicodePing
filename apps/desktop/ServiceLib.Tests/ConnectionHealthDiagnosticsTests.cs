using System.Reflection;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public class ConnectionHealthDiagnosticsTests
{
    [Fact]
    public async Task HistoryBoundsAndSanitizesActualProbeOutcomes()
    {
        const string privateData = "https://private.example/192.0.2.1?token=abcd";
        var type = typeof(DiagnosticArchive).Assembly.GetType("ServiceLib.Services.ConnectionHealthDiagnostics")!;
        MethodInfo Method(string name) => type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;
        var observe = Method("ObserveAsync").MakeGenericMethod(typeof(string));
        var record = Method("Record");
        var p = record.GetParameters();
        object Trigger(string name) => Enum.Parse(p[0].ParameterType, name);
        object Stage(string name) => Enum.Parse(p[1].ParameterType, name);
        object Outcome(string name) => Enum.Parse(p[3].ParameterType, name);
        var route = Method("ClassifyRoute").Invoke(null, [true, privateData])!;
        Assert.Equal("FoxUnspecified", route.ToString());
        var warp = Method("ClassifyRoute").Invoke(null, [true, "fox-via-warp"])!;
        Assert.Equal("FoxViaWarp", warp.ToString());
        record.Invoke(null, [Trigger("AutoCheck"), Stage("Availability"), route, Outcome("NotConnected"), 0L]);
        for (var i = 0; i < 70; i++)
            record.Invoke(null, [Trigger("AutoCheck"), Stage("ExitLookup"), route, Outcome("NoResult"), long.MaxValue]);
        var calls = 0;
        var observed = (Task<string>)observe.Invoke(null, [Trigger("Manual"), Stage("ProxiedHttp"), warp,
            (Func<Task<string>>)(() => { calls++; return Task.FromResult(privateData); }), (Func<string, bool>)(_ => true)])!;
        Assert.Equal(privateData, await observed);
        Assert.Equal(1, calls);
        var failure = new IOException(privateData);
        var failed = (Task<string>)observe.Invoke(null, [Trigger("Manual"), Stage("ExitLookup"), warp,
            (Func<Task<string>>)(() => Task.FromException<string>(failure)), (Func<string, bool>)(_ => false)])!;
        Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => failed));

        var snapshot = (string)Method("Snapshot").Invoke(null, null)!;
        var rows = snapshot.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(65, rows.Length);
        Assert.Equal("trigger\tstage\troute\toutcome\telapsed_ms", rows[0]);
        Assert.Equal("AutoCheck\tExitLookup\tFoxUnspecified\tNoResult\t60000", rows[1]);
        Assert.StartsWith("Manual\tProxiedHttp\tFoxViaWarp\tPassed\t", rows[^2]);
        Assert.StartsWith("Manual\tExitLookup\tFoxViaWarp\tError\t", rows[^1]);
        Assert.DoesNotContain("NotConnected", snapshot);
        Assert.DoesNotContain("private.example", snapshot);
        Assert.DoesNotContain("192.0.2.1", snapshot);
        Assert.DoesNotContain("abcd", snapshot);
    }
}
