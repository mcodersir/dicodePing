using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace ServiceLib.Handler;

/// <summary>Serializes saves in this process only. Does not lock mutations to the caller's in-memory model.</summary>
internal sealed class AtomicConfigFile
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const UnixFileMode PrivateUnixMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly SemaphoreSlim _gate = new(1, 1);

    internal async Task<bool> WriteAsync(
        string path, Func<string?> serialize, CancellationToken cancellationToken = default,
        Func<bool>? stillValid = null, Action? publishCommitted = null, Func<Task<bool>>? confirmBeforeCommit = null)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? ownedStage = null;
        try
        {
            var text = serialize();
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            path = Path.GetFullPath(path);
            // The stage and destination must be on the same filesystem for atomic replacement.
            var stage = Path.Combine(Path.GetDirectoryName(path)!, $".dicode-config-{Guid.NewGuid():N}.tmp");
            await using (var stream = OpenPrivateStage(stage))
            {
                ownedStage = stage;
                await using (var writer = new StreamWriter(stream, Utf8, leaveOpen: true))
                {
                    await writer.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
                    await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                // Synchronous disk flush is performed off the UI thread.
                await Task.Run(() => stream.Flush(flushToDisk: true), cancellationToken).ConfigureAwait(false);
            }

            // Await the route preflight before checking the revision and selection once more.
            if (confirmBeforeCommit is not null && !await confirmBeforeCommit().ConfigureAwait(false))
                return false;
            if (stillValid is not null && !stillValid())
                return false;

            if (OperatingSystem.IsWindows())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (File.Exists(path))
                {
                    // Preserve the existing Windows file's ACL. Never downgrade to delete-and-move.
                    File.Replace(stage, path, destinationBackupFileName: null, ignoreMetadataErrors: false);
                }
                else
                {
                    File.Move(stage, path);
                }
            }
            else
            {
                if (File.Exists(path))
                {
                    // Preserve stricter bits on existing files without making the stage or target public.
                    var mode = File.GetUnixFileMode(stage) & File.GetUnixFileMode(path);
                    File.SetUnixFileMode(stage, mode);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(stage, path, overwrite: true);
            }

            // Do not observe cancellation after a successful commit.
            ownedStage = null;
            publishCommitted?.Invoke();
            return true;
        }
        finally
        {
            if (ownedStage is not null)
            {
                try { File.Delete(ownedStage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            _gate.Release();
        }
    }

    private static FileStream OpenPrivateStage(string stage)
    {
        if (OperatingSystem.IsWindows())
        {
            return OpenWindowsStage(stage);
        }

        return new FileStream(stage, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
            UnixCreateMode = PrivateUnixMode,
        });
    }

    [SupportedOSPlatform("windows")]
    private static FileStream OpenWindowsStage(string stage)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException("No current Windows user.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.Modify, AccessControlType.Allow));
        return new FileInfo(stage).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
            bufferSize: 4096, FileOptions.Asynchronous, security);
    }
}
