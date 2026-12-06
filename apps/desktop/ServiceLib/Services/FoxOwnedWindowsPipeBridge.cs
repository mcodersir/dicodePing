using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace ServiceLib.Services;

/// <summary>A current-user-only Windows pipe for one already-started and verified Go helper.</summary>
internal sealed class FoxOwnedWindowsPipeBridge : IAsyncDisposable
{
    internal const byte Ack = 0x46;
    private const int BufferSize = 16_384;
    private readonly CancellationTokenSource stop = new();
    private int disposeStarted;

    private FoxOwnedWindowsPipeBridge(string name, NamedPipeServerStream server, Process child,
        FoxOwnedWindowsSession provider, CancellationToken lifetime, TimeSpan claimTimeout)
    {
        SocketName = name;
        OwnerPid = Environment.ProcessId;
        Completion = ServeAsync(server, child, provider, lifetime, claimTimeout);
    }

    internal string SocketName { get; }
    internal int OwnerPid { get; }
    internal Task Completion { get; }

    /// <summary>Ownership of provider transfers after success; caller retains the verified helper Process.</summary>
    [SupportedOSPlatform("windows")]
    internal static FoxOwnedWindowsPipeBridge Start(Process verifiedGoChild, FoxOwnedWindowsSession provider,
        CancellationToken lifetime, TimeSpan? claimTimeout = null)
    {
        var limit = claimTimeout ?? TimeSpan.FromSeconds(4);
        lifetime.ThrowIfCancellationRequested();
        if (limit <= TimeSpan.Zero || limit > TimeSpan.FromSeconds(10) ||
            verifiedGoChild.Id <= 0 || verifiedGoChild.Id == Environment.ProcessId ||
            verifiedGoChild.HasExited || !provider.IsAlive)
            throw Unavailable();

        string name = "dicode-fox-stream-" + Guid.NewGuid().ToString("D");
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw Unavailable();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.SetOwner(user);
        // CurrentUserOnly would discard an explicit ACL. Add the user only, and
        // reject network logons even if SMB authenticates them as the same user.
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        var listener = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, BufferSize, BufferSize, acl,
            HandleInheritability.None);
        return new FoxOwnedWindowsPipeBridge(name, listener, verifiedGoChild, provider, lifetime, limit);
    }

    private async Task ServeAsync(NamedPipeServerStream server, Process child, FoxOwnedWindowsSession provider,
        CancellationToken lifetime, TimeSpan claimTimeout)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, lifetime);
        Task childWatch = WatchChildAsync(child, session);
        try
        {
            FoxOwnedWindowsSession.Pipes pipes;
            using (var claim = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
            {
                claim.CancelAfter(claimTimeout);
                while (true)
                {
                    await server.WaitForConnectionAsync(claim.Token).ConfigureAwait(false);
                    if (!child.HasExited && GetNamedPipeClientProcessId(server.SafePipeHandle, out uint pid) &&
                        pid == (uint)child.Id && !child.HasExited)
                        break;
                    server.Disconnect();
                }
                claim.Token.ThrowIfCancellationRequested();
                // No peer receives a byte before the kernel PID check and one-shot adoption.
                pipes = provider.Adopt();
                await server.WriteAsync(new byte[] { Ack }.AsMemory(), claim.Token).ConfigureAwait(false);
                await server.FlushAsync(claim.Token).ConfigureAwait(false);
                claim.Token.ThrowIfCancellationRequested();
            }
            await RelayAsync(server, pipes.Input, pipes.Output, async () =>
            {
                server.Dispose();
                await provider.DisposeAsync().ConfigureAwait(false);
            }, session.Token).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is IOException or InvalidOperationException or OperationCanceledException)
        {
            // Expected EOF/abort; do not log payload or names.
        }
        finally
        {
            session.Cancel();
            server.Dispose();
            await provider.DisposeAsync().ConfigureAwait(false);
            await childWatch.ConfigureAwait(false);
        }
    }

    // Shared by the actual private relay and the bounded local transport fixture.
    internal static async Task RelayAsync(Stream client, Stream providerInput, Stream providerOutput,
        Func<ValueTask> shutdown, CancellationToken lifetime)
    {
        using var stopRelay = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        Task upload = PumpAsync(client, providerOutput, stopRelay.Token);
        Task download = PumpAsync(providerInput, client, stopRelay.Token);
        try { await Task.WhenAny(upload, download).WaitAsync(lifetime).ConfigureAwait(false); }
        finally
        {
            stopRelay.Cancel();
            await shutdown().ConfigureAwait(false);
            try { await Task.WhenAll(upload, download).ConfigureAwait(false); }
            catch (Exception failure) when (failure is IOException or InvalidOperationException or OperationCanceledException) { }
        }
    }

    private static async Task PumpAsync(Stream input, Stream output, CancellationToken lifetime)
    {
        var buffer = new byte[BufferSize];
        while (true)
        {
            int read = await input.ReadAsync(buffer.AsMemory(), lifetime).ConfigureAwait(false);
            if (read == 0) return;
            await output.WriteAsync(buffer.AsMemory(0, read), lifetime).ConfigureAwait(false);
            await output.FlushAsync(lifetime).ConfigureAwait(false);
        }
    }

    private static async Task WatchChildAsync(Process child, CancellationTokenSource session)
    {
        try
        {
            await child.WaitForExitAsync(session.Token).ConfigureAwait(false);
            session.Cancel();
        }
        catch (OperationCanceledException) { }
        catch (InvalidOperationException) { session.Cancel(); }
    }

    public async ValueTask DisposeAsync()
    {
        bool ownsDispose = Interlocked.Exchange(ref disposeStarted, 1) == 0;
        if (ownsDispose) stop.Cancel();
        try { await Completion.ConfigureAwait(false); }
        finally { if (ownsDispose) stop.Dispose(); }
    }

    private static IOException Unavailable() => new("Private Fox pipe unavailable");

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientPid);
}
