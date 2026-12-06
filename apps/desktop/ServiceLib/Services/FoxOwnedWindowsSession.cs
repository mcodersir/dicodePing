using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;

namespace ServiceLib.Services;

/// <summary>One dedicated child, one verified HELLO/GO, and one adoption of its private pipes.</summary>
internal sealed class FoxOwnedWindowsSession : IAsyncDisposable
{
    private const int Waiting = 0, Adopted = 1, Closed = 2;
    private const uint Magic = 0x44504631;
    private const byte Go = 0x44;
    private readonly Process child;
    private readonly IDisposable? imageLock, identityLock;
    private readonly Stream input, output;
    private readonly CancellationTokenSource stopping = new();
    private readonly TaskCompletionSource adoptedOrClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenRegistration callerRegistration;
    private int state = Waiting;

    private FoxOwnedWindowsSession(Process child, IDisposable? imageLock, IDisposable? identityLock)
    {
        this.child = child;
        this.imageLock = imageLock;
        this.identityLock = identityLock;
        input = child.StandardOutput.BaseStream;
        output = child.StandardInput.BaseStream;
    }

    /// <summary>Checks only HELLO, including the actual OS child PID. READY belongs to the adopter.</summary>
    internal static async Task<FoxOwnedWindowsSession> InitializeAsync(
        Process child, IDisposable? imageLock, IDisposable? identityLock, CancellationToken lifetime,
        TimeSpan? helloTimeout = null, TimeSpan? adoptionTimeout = null)
    {
        FoxOwnedWindowsSession? session = null;
        try
        {
            session = new FoxOwnedWindowsSession(child, imageLock, identityLock);
            TimeSpan helloLimit = helloTimeout ?? TimeSpan.FromSeconds(3);
            TimeSpan adoptionLimit = adoptionTimeout ?? TimeSpan.FromSeconds(5);
            if (helloLimit <= TimeSpan.Zero || adoptionLimit <= TimeSpan.Zero) throw ProtocolError();
            session.callerRegistration = lifetime.Register(static owner =>
            {
                var generation = (FoxOwnedWindowsSession)owner!;
                _ = Task.Run(async () => await generation.DisposeAsync().ConfigureAwait(false));
            }, session);
            lifetime.ThrowIfCancellationRequested();
            _ = session.DrainErrorAsync(); // Nothing from stderr is logged or used for readiness.
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime, session.stopping.Token))
            {
                limit.CancelAfter(helloLimit);
                var hello = new byte[8];
                // The exact inherited FileStream is given to the adopter: no line reader,
                // read-ahead, or closure can steal buffered frame bytes.
                await session.input.ReadExactlyAsync(hello.AsMemory(), limit.Token).AsTask()
                    .WaitAsync(limit.Token).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt32BigEndian(hello.AsSpan(0, 4)) != Magic ||
                    BinaryPrimitives.ReadUInt32BigEndian(hello.AsSpan(4, 4)) != (uint)child.Id ||
                    !session.IsAlive) throw ProtocolError();
                await session.output.WriteAsync(new byte[] { Go }.AsMemory(), limit.Token).AsTask()
                    .WaitAsync(limit.Token).ConfigureAwait(false);
                await session.output.FlushAsync(limit.Token).WaitAsync(limit.Token).ConfigureAwait(false);
            }
            _ = session.WatchChildAsync();
            _ = session.WatchAdoptionAsync(adoptionLimit);
            lifetime.ThrowIfCancellationRequested();
            if (!session.IsAlive) throw ProtocolError();
            return session;
        }
        catch
        {
            if (session != null) await session.DisposeAsync().ConfigureAwait(false);
            else
            {
                Kill(child);
                child.Dispose();
                imageLock?.Dispose();
                identityLock?.Dispose();
            }
            throw;
        }
    }

    internal bool IsAlive
    {
        get
        {
            if (Volatile.Read(ref state) == Closed) return false;
            try { return !child.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    /// <summary>Transfer both channels once. Adopter owns OPEN/READY, streaming and Mozilla TLS.</summary>
    internal Pipes Adopt()
    {
        if (Interlocked.CompareExchange(ref state, Adopted, Waiting) != Waiting) throw ProtocolError();
        adoptedOrClosed.TrySetResult();
        if (!IsAlive) { _ = DisposeAsync(); throw ProtocolError(); }
        return new Pipes(this);
    }

    internal sealed class Pipes : IAsyncDisposable
    {
        private readonly FoxOwnedWindowsSession owner;
        internal Pipes(FoxOwnedWindowsSession owner) { this.owner = owner; }
        internal Stream Input => owner.input;
        internal Stream Output => owner.output;
        public ValueTask DisposeAsync() => owner.DisposeAsync();
    }

    private async Task DrainErrorAsync()
    {
        try { await child.StandardError.BaseStream.CopyToAsync(Stream.Null, stopping.Token).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException) { }
    }

    private async Task WatchChildAsync()
    {
        try
        {
            await child.WaitForExitAsync(stopping.Token).ConfigureAwait(false);
            await DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or InvalidOperationException) { }
    }

    private async Task WatchAdoptionAsync(TimeSpan timeout)
    {
        try { await adoptedOrClosed.Task.WaitAsync(timeout, stopping.Token).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            if (Interlocked.CompareExchange(ref state, Closed, Waiting) == Waiting)
                await CleanUpAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref state, Closed) != Closed) return new ValueTask(CleanUpAsync());
        return new ValueTask(closed.Task);
    }

    private async Task CleanUpAsync()
    {
        adoptedOrClosed.TrySetResult();
        stopping.Cancel();
        // An adopter may be blocked on IO. Giving the child EOF and disposing
        // readers cannot be prerequisites for killing the exact process.
        _ = Task.Run(() => CloseStream(output));
        try
        {
            if (!await ExitedWithinAsync(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false))
            {
                Kill(child);
                await ExitedWithinAsync(TimeSpan.FromMilliseconds(600)).ConfigureAwait(false);
            }
        }
        finally
        {
            callerRegistration.Dispose();
            _ = Task.Run(() => CloseStream(input));
            try { child.Dispose(); }
            finally
            {
                try { imageLock?.Dispose(); }
                finally
                {
                    try { identityLock?.Dispose(); }
                    finally { stopping.Dispose(); closed.TrySetResult(); }
                }
            }
        }
    }

    private async Task<bool> ExitedWithinAsync(TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        try { await child.WaitForExitAsync(limit.Token).ConfigureAwait(false); return true; }
        catch (OperationCanceledException) { return false; }
        catch (InvalidOperationException) { return true; }
    }

    internal static void Kill(Process child)
    {
        try { if (!child.HasExited) child.Kill(); }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
    }

    private static void CloseStream(Stream stream)
    {
        try { stream.Dispose(); } catch (IOException) { }
    }

    private static IOException ProtocolError() => new("Protected Fox provider protocol unavailable");
}
