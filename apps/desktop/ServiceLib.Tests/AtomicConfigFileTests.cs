using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using ServiceLib.Handler;
using Xunit;

namespace ServiceLib.Tests;

public sealed class AtomicConfigFileTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("dicode-config-tests-");
    private string Target => Path.Combine(_root.FullName, "guiNConfig.json");

    [Fact]
    public async Task ReplacesWholeFileAndNeverLeavesStage()
    {
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "{\"old\":\"سلام\"}", TestContext.Current.CancellationToken));
        Assert.True(await file.WriteAsync(Target, () => "{\"new\":\"سلام\"}", TestContext.Current.CancellationToken));
        Assert.Equal(Encoding.UTF8.GetBytes("{\"new\":\"سلام\"}"), await File.ReadAllBytesAsync(Target, TestContext.Current.CancellationToken));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task OverlappingSavesSerializeTheirCallbacksAndTargetReplacement()
    {
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondEntered = false;
        var first = Task.Run(() => file.WriteAsync(Target, () =>
        {
            firstEntered.SetResult();
            releaseFirst.Task.WaitAsync(token).GetAwaiter().GetResult();
            return "{\"generation\":1}";
        }, token), token);
        Task<bool>? second = null;
        try
        {
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            second = file.WriteAsync(Target, () => { secondEntered = true; return "{\"generation\":2}"; }, token);
            Assert.False(second.IsCompleted);
            Assert.False(secondEntered);
        }
        finally
        {
            releaseFirst.TrySetResult();
            await first;
            if (second is not null) await second;
        }

        Assert.True(await first);
        Assert.True(await second!);
        Assert.True(secondEntered);
        Assert.Equal("{\"generation\":2}", await File.ReadAllTextAsync(Target, token));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task EncodingFailureAfterCreatingStageLeavesOriginalAndAllowsRetry()
    {
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "original", token));

        await Assert.ThrowsAsync<EncoderFallbackException>(
            () => file.WriteAsync(Target, () => new string('a', 8192) + "\uD800", token));
        Assert.Equal("original", await File.ReadAllTextAsync(Target, token));
        AssertOnlyTarget();
        Assert.True(await file.WriteAsync(Target, () => "retry", token));
        Assert.Equal("retry", await File.ReadAllTextAsync(Target, token));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task CancellationBeforeCommitAndEmptySerializationPreserveOriginal()
    {
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "original", token));

        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => file.WriteAsync(Target, () => { cancelled.Cancel(); return "discard"; }, cancelled.Token));
        Assert.False(await file.WriteAsync(Target, () => string.Empty, token));
        Assert.Equal("original", await File.ReadAllTextAsync(Target, token));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task UnixCreateIsPrivateAndExistingStricterModeIsNotBroadened()
    {
        if (OperatingSystem.IsWindows()) return;
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "original", token));
        const UnixFileMode permitted = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(Target) & ~permitted);
        File.SetUnixFileMode(Target, UnixFileMode.UserRead);
        Assert.True(await file.WriteAsync(Target, () => "replacement", token));
        Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task NativeMoveFailureKeepsDestinationDirectoryAndRemovesStage()
    {
        Directory.CreateDirectory(Target);
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        await Assert.ThrowsAnyAsync<IOException>(() => file.WriteAsync(Target, () => "must not replace directory", token));
        Assert.True(Directory.Exists(Target));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task CancelledPendingWriterDoesNotSerializeOrConsumeTheSaveGate()
    {
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "original", token));

        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Task.Run(() => file.WriteAsync(Target, () =>
        {
            firstEntered.SetResult();
            releaseFirst.Task.WaitAsync(token).GetAwaiter().GetResult();
            return "next";
        }, token), token);
        try
        {
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), token);
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
            var pending = file.WriteAsync(Target, () => throw new InvalidOperationException("Must not serialize."), cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
            Assert.Equal("original", await File.ReadAllTextAsync(Target, token));
        }
        finally
        {
            releaseFirst.TrySetResult();
            await first;
        }
        Assert.Equal("next", await File.ReadAllTextAsync(Target, token));
        AssertOnlyTarget();
    }

    [Fact]
    public async Task WindowsCreatesPrivateFileAndReplacementRetainsDestinationAcl()
    {
        if (!OperatingSystem.IsWindows()) return;
        var token = TestContext.Current.CancellationToken;
        var file = new AtomicConfigFile();
        Assert.True(await file.WriteAsync(Target, () => "original", token));
        using var identity = WindowsIdentity.GetCurrent();
        var sid = Assert.IsType<SecurityIdentifier>(identity.User);
        var info = new FileInfo(Target);
        var security = info.GetAccessControl(AccessControlSections.Access);
        Assert.True(security.AreAccessRulesProtected);
        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
        Assert.False(rule.IsInherited);
        Assert.Equal(sid, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);

        // Deliberately make a different owner-only ACL to prove ACL preservation, not merely privacy.
        security.ResetAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, AccessControlType.Allow));
        info.SetAccessControl(security);
        var prior = info.GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        Assert.True(await file.WriteAsync(Target, () => "replacement", token));
        var after = info.GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        Assert.Equal(prior, after);
        AssertOnlyTarget();
    }

    private void AssertOnlyTarget() => Assert.Equal(Target, Assert.Single(Directory.GetFileSystemEntries(_root.FullName)));
    public void Dispose() => _root.Delete(recursive: true);
}
