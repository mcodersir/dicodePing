using Xunit;

namespace ServiceLib.Tests;

public sealed class CoreReportOutputTests
{
    private sealed class Collector(Action<string> collect) : IObserver<string>
    {
        public void OnNext(string value) => collect(value);
        public void OnError(Exception error) { }
        public void OnCompleted() { }
    }

    [Fact]
    public void DistinguishesRecoverableLookupWarningFromNativeFailures()
    {
        const string prefix = "2026/12/27 02:01:49.985614 ";
        Assert.Equal(NLog.LogLevel.Warn, Logging.CoreLogLevel(prefix + "[Error] app/router: Unables to find local process name: common/net: not found"));
        Assert.Equal(NLog.LogLevel.Error, Logging.CoreLogLevel(prefix + "[Error] app/router: another fault"));
        Assert.Equal(NLog.LogLevel.Warn, Logging.CoreLogLevel(prefix + "[Warning] network change"));
        Assert.Equal(NLog.LogLevel.Info, Logging.CoreLogLevel(prefix + "accepted tcp:synthetic [Error] remote text"));
    }

    [Fact]
    public async Task ProcessReportPublishesOneRedactedLineAndRetainsReadiness()
    {
        var marker = "fixture-core-report-" + Guid.NewGuid().ToString("N");
        var synthetic = $"2026/12/27 02:01:49.985614 [Error] {marker} token=fixture-secret-123";
        var shell = OperatingSystem.IsWindows() ? "powershell.exe" : "/bin/sh";
        var args = OperatingSystem.IsWindows()
            ? $"-NoProfile -NonInteractive -Command \"Write-Output '{synthetic}'; Write-Output 'sing-box started'; Start-Sleep -Seconds 4\""
            : $"-c \"echo '{synthetic}'; echo 'sing-box started'; sleep 4\"";
        var events = new ConcurrentQueue<string>();
        using var subscription = AppEvents.SendMsgViewRequested.AsObservable().Subscribe(new Collector(line =>
        {
            if (line.Contains(marker)) events.Enqueue(line);
        }));
        using var child = new ProcessService(shell, args, Path.GetTempPath(), true, false, null,
            (_, line) => { NoticeManager.Instance.SendMessage(line); return Task.CompletedTask; });
        try
        {
            await child.StartAsync();
            await child.WaitForStartupAsync(TimeSpan.FromSeconds(4));
            Assert.True(child.StartupCompleted);
            var record = Assert.Single(events);
            Assert.Contains("-ERROR Core:", record);
            Assert.DoesNotContain("fixture-secret-123", record);
            Assert.Contains(marker, child.RecentOutput);
        }
        finally { await child.StopAsync(); }
    }
}