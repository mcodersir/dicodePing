using System.Text;

namespace ServiceLib.Common;

/// <summary>Local synthetic-coordinate storage. Never uses the configurable report/export path.</summary>
public static class GpsLabStore
{
    private static string PathForPoints()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(profile))
            throw new IOException("No local profile folder");
        return Path.Combine(profile, "DicodePing", "gps-lab-points-v1");
    }

    public static GpsLabPoints Load()
    {
        try
        {
            string path = PathForPoints();
            RejectRedirect(Path.GetDirectoryName(path)!);
            RejectRedirect(path);
            using var stream = File.OpenRead(path);
            var buffer = new byte[GpsLabPoints.MaxBytes + 1];
            int read = stream.ReadAtLeast(buffer, buffer.Length, false);
            return read > GpsLabPoints.MaxBytes ? new() : GpsLabPoints.Parse(Encoding.ASCII.GetString(buffer, 0, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(); }
    }

    public static bool Save(GpsLabPoints points)
    {
        string? staged = null;
        try
        {
            string path = PathForPoints();
            string folder = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(folder);
            RejectRedirect(folder);
            RejectRedirect(path);
            staged = Path.Combine(folder, ".gps-lab-" + Guid.NewGuid().ToString("N"));
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(staged, options))
            {
                stream.Write(Encoding.ASCII.GetBytes(points.Serialize()));
                stream.Flush(flushToDisk: true);
            }
            File.Move(staged, path, overwrite: true);
            staged = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            if (staged is not null)
                try { File.Delete(staged); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void RejectRedirect(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("GPS lab storage is redirected");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}

/// <summary>One serialized local I/O worker; at most one write in flight and one latest snapshot waiting.</summary>
public sealed class GpsLabPersistence
{
    public enum SaveResult { Written, Failed, Superseded }

    public static GpsLabPersistence Shared { get; } = new(GpsLabStore.Load, GpsLabStore.Save);

    private readonly object _gate = new();
    private readonly Func<GpsLabPoints> _read;
    private readonly Func<GpsLabPoints, bool> _write;
    private Task<string>? _initialRead;
    private string? _latest;
    private Write? _pending;
    private bool _draining;

    private sealed record Write(string Snapshot, TaskCompletionSource<SaveResult> Completion);

    internal GpsLabPersistence(Func<GpsLabPoints> read, Func<GpsLabPoints, bool> write)
        => (_read, _write) = (read, write);

    // Every window receives its own model copy; cancellation only stops that
    // window observing the read, not the shared read for another window.
    public async Task<GpsLabPoints> LoadAsync(CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        Task<string> reading;
        lock (_gate)
        {
            if (_latest is not null) return GpsLabPoints.Parse(_latest);
            reading = EnsureRead();
        }
        var disk = await reading.WaitAsync(cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        lock (_gate) return GpsLabPoints.Parse(_latest ?? disk);
    }

    public Task<SaveResult> QueueSave(GpsLabPoints points)
    {
        var entry = new Write(points.Serialize(), new(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_gate)
        {
            _latest = entry.Snapshot;
            _pending?.Completion.SetResult(SaveResult.Superseded);
            _pending = entry;
            if (!_draining)
            {
                _draining = true;
                var reading = EnsureRead();
                _ = Task.Run(() => DrainAsync(reading));
            }
        }
        return entry.Completion.Task;
    }

    private Task<string> EnsureRead() => _initialRead ??= Task.Run(() =>
    {
        try { return _read().Serialize(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return ""; }
    });

    private async Task DrainAsync(Task<string> reading)
    {
        await reading.ConfigureAwait(false);
        while (true)
        {
            Write entry;
            lock (_gate)
            {
                if (_pending is not { } waiting)
                {
                    _draining = false;
                    return;
                }
                entry = waiting;
                _pending = null;
            }
            bool ok;
            try { ok = _write(GpsLabPoints.Parse(entry.Snapshot)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { ok = false; }
            entry.Completion.SetResult(ok ? SaveResult.Written : SaveResult.Failed);
        }
    }
}
