using Xunit;

namespace ServiceLib.Tests;

public sealed class UsqueRegistrationTests
{
    private const string Identity = """{"private_key":"test-key","endpoint_pub_key":"test-pub","id":"fixture","access_token":"fake-token","endpoint_v4":"192.0.2.1","ipv4":"192.0.2.2"}""";

    [Fact]
    public async Task IncompleteIdentityIsPreservedOnFailureThenReplacedOnlyOnSuccess()
    {
        var dir = Directory.CreateTempSubdirectory("dicode-usque-fixture-");
        var path = Path.Combine(dir.FullName, "identity.json");
        await File.WriteAllTextAsync(path, """{"private_key":"partial"}""", TestContext.Current.CancellationToken);
        Assert.False(EntryHopService.IsValidUsqueIdentityFile(path));
        var attempts = 0;
        await Assert.ThrowsAsync<EntryHopService.UsqueRegistrationException>(() =>
            EntryHopService.EnsureUsqueIdentityAsync(path, async (candidate, cancellationToken) =>
            {
                attempts++;
                Assert.NotEqual(path, candidate);
                await File.WriteAllTextAsync(candidate, """{"id":"incomplete"}""", cancellationToken);
            }, TestContext.Current.CancellationToken));
        Assert.Equal("""{"private_key":"partial"}""", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
        Assert.Empty(dir.GetFiles("*.pending"));
        await EntryHopService.EnsureUsqueIdentityAsync(path, async (candidate, cancellationToken) =>
        {
            attempts++;
            await File.WriteAllTextAsync(candidate, Identity, cancellationToken);
        }, TestContext.Current.CancellationToken);
        Assert.True(EntryHopService.IsValidUsqueIdentityFile(path));
        Assert.Single(dir.GetFiles("*.backup"));
        await EntryHopService.EnsureUsqueIdentityAsync(path, (_, _) =>
        {
            attempts++;
            throw new Exception("Valid stored identity must not be re-registered");
        }, TestContext.Current.CancellationToken);
        Assert.Equal(2, attempts);
        foreach (var f in dir.GetFiles()) f.Delete();
        dir.Delete();
    }

    [Theory]
    [InlineData("2026/12/21 01:00:00 Failed to register: token-secret", "provider registration")]
    [InlineData("Failed to enroll key: secret", "key enrollment")]
    [InlineData("Failed to save config: secret", "identity write")]
    [InlineData("Failed to read response: EOF", "unexpected interactive prompt")]
    [InlineData("arbitrary sensitive response", null)]
    public void ReportsOnlyAllowlistedStages(string message, string? stage)
        => Assert.Equal(stage, EntryHopService.UsqueRegistrationFailureStage(message));

    private static ProcessStartInfo FakeHelper(string windows, string unix)
    {
        var info = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("powershell.exe")
            : new ProcessStartInfo("/bin/sh");
        foreach (var arg in OperatingSystem.IsWindows()
            ? new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", windows }
            : new[] { "-c", unix })
            info.ArgumentList.Add(arg);
        return info;
    }

    [Fact]
    public async Task DrainBothPipesAndReportSafeFailure()
    {
        var helper = FakeHelper(
            "1..2000 | ForEach-Object { [Console]::Out.WriteLine(('x' * 128));[Console]::Error.WriteLine(('y' * 128)) }; [Console]::Error.WriteLine('Failed to enroll key: DO_NOT_LOG');exit 7",
            "i=0; while [ $i -lt 2000 ]; do printf '%0128d\\n' 0; printf '%0128d\\n' 0 >&2; i=$((i+1)); done; echo 'Failed to enroll key: DO_NOT_LOG' >&2; exit 7");
        var error = await Assert.ThrowsAsync<EntryHopService.UsqueRegistrationException>(() =>
            EntryHopService.RunUsqueRegistrationAsync(helper, TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken));
        Assert.Contains("key enrollment; exit=7", error.Message);
        Assert.DoesNotContain("DO_NOT_LOG", error.Message);
    }

    [Fact]
    public async Task TimeoutDoesNotLeaveHelperWaiting()
    {
        var helper = FakeHelper("Start-Sleep -Seconds 30", "sleep 30");
        var watch = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<EntryHopService.UsqueRegistrationException>(() =>
            EntryHopService.RunUsqueRegistrationAsync(helper, TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken));
        Assert.Contains("timed out", error.Message);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CancellationIsNotARegistrationFailure()
    {
        var helper = FakeHelper("Start-Sleep -Seconds 30", "sleep 30");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            EntryHopService.RunUsqueRegistrationAsync(helper, TimeSpan.FromSeconds(20), cts.Token));
    }
}
