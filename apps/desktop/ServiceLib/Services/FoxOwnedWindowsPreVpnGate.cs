using System.Runtime.Versioning;

namespace ServiceLib.Services;

/// <summary>
/// One gate per DicodePing core owner. A preparation lease excludes all owned
/// VPN/TUN transitions until the enrollment attempt finishes. Not an OS VPN lock.
/// </summary>
internal sealed class FoxOwnedWindowsPreVpnGate
{
    private readonly SemaphoreSlim _transition = new(1, 1);

    // Every app-owned VPN/TUN start and restart must take this before any process or
    // routes are changed. Pair with the owner's lifecycle lock using one lock order.
    internal async Task<Lease> EnterVpnMutationAsync(CancellationToken cancellation = default)
    {
        await _transition.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            return new Lease(_transition, cancellation);
        }
        catch
        {
            _transition.Release();
            throw;
        }
    }

    // Do not queue enrollment behind an active transition: the user must approve a
    // new attempt when disconnected and the owner can prove it. Check while locked.
    internal Lease? TryBeginPreparation(Func<bool> ownerIsDisconnected, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(ownerIsDisconnected);
        cancellation.ThrowIfCancellationRequested();
        if (!_transition.Wait(0, cancellation)) return null;
        bool owned = false;
        try
        {
            if (!ownerIsDisconnected()) return null;
            cancellation.ThrowIfCancellationRequested();
            var lease = new Lease(_transition, cancellation);
            owned = true;
            return lease;
        }
        finally
        {
            if (!owned) _transition.Release();
        }
    }

    /// <summary>Call only from an already approved foreground action, under normal app lifecycle ownership.</summary>
    [SupportedOSPlatform("windows")]
    internal async Task<bool> PrepareApprovedAsync(Func<bool> ownerIsDisconnected,
        string trustedInstalledRoot, byte[] signedProviderSha256, byte[] approvedCaPem,
        CancellationToken cancellation = default)
    {
        if (!OperatingSystem.IsWindows()) return false;
        cancellation.ThrowIfCancellationRequested();
        using var preparation = TryBeginPreparation(ownerIsDisconnected, cancellation);
        if (preparation is null) return false;
        string stateRoot;
        try { stateRoot = EnsurePrivateAppRoot(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return false; }
        // The controller supplies these immutable trust inputs from its signed
        // installed package. The gate never downloads trust or uses user data paths.
        return await FoxOwnedWindowsEnrollmentStore.ProvisionAsync(trustedInstalledRoot, stateRoot,
            signedProviderSha256, approvedCaPem, () => preparation.IsHeld && ownerIsDisconnected(),
            preparation.Cancellation).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows")]
    internal static string EnsurePrivateAppRoot()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local) || !Path.IsPathFullyQualified(local) || local.Length < 4 ||
            !char.IsAsciiLetter(local[0]) || local[1] != ':' || local[2] != '\\')
            throw InvalidRoot();
        string canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(local));
        if (!canonical.Equals(Path.TrimEndingDirectorySeparator(local), StringComparison.OrdinalIgnoreCase) ||
            canonical[3..].Split('\\').Any(s => s.Length == 0 || s.EndsWith('.') || s.EndsWith(' ') ||
                s.Contains('/') || s.Contains(':')))
            throw InvalidRoot();
        var drive = new DriveInfo(canonical[..3]);
        if (drive.DriveType != DriveType.Fixed || !drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
            throw InvalidRoot();

        // Require an existing real profile parent. Enrollment store applies protected
        // current-user DACLs to its own state folder/record inside this product root.
        CheckDirectories(canonical);
        string root = Path.Combine(canonical, "DicodePing");
        Directory.CreateDirectory(root);
        CheckDirectories(root);
        return root;
    }

    private static void CheckDirectories(string path)
    {
        for (string? item = path; item != null; item = Path.GetDirectoryName(item))
        {
            var attributes = File.GetAttributes(item);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw InvalidRoot();
        }
    }

    private static IOException InvalidRoot() => new("Invalid protected Fox application root");

    internal sealed class Lease : IDisposable
    {
        private SemaphoreSlim? _semaphore;
        private readonly CancellationTokenSource _revocation;
        internal CancellationToken Cancellation { get; }

        internal Lease(SemaphoreSlim semaphore, CancellationToken owner)
        {
            _revocation = CancellationTokenSource.CreateLinkedTokenSource(owner);
            Cancellation = _revocation.Token;
            _semaphore = semaphore;
        }

        // Revocation disallows further work immediately but does NOT release the
        // semaphore; the worker must finish canceling/closing before owner disposal.
        internal bool IsHeld => Volatile.Read(ref _semaphore) != null && !Cancellation.IsCancellationRequested;
        internal async Task RevokeAsync()
        {
            try { await _revocation.CancelAsync().ConfigureAwait(false); }
            catch (ObjectDisposedException) { }
        }

        // Dispose only after the operation has returned, not straight from the UI
        // Cancel handler. That handler should revoke/cancel the linked token instead.
        public void Dispose()
        {
            var semaphore = Interlocked.Exchange(ref _semaphore, null);
            if (semaphore is null) return;
            _revocation.Dispose();
            semaphore.Release();
        }
    }
}
