package com.v2ray.ang.core;

import android.net.Credentials;
import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.os.Process;

import java.io.Closeable;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.Objects;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/**
 * One-shot, process-owned local IPC. The caller must pass the random socket
 * name only to the launched Go child and revoke this bridge on that child’s
 * exit. The Go side independently checks the Android owner's kernel credentials.
 * Does not start any native provider, decode Fox data, or open a TCP listener.
 */
final class FoxOwnedProviderUnixBridge implements Closeable {
    static final int ACK = 0x46;
    private static final int BUFFER_BYTES = 16_384;
    private static final int ACK_WRITE_MS = 800;

    interface PipeOwner extends Closeable { PipePair adopt() throws IOException; }

    static final class PipePair {
        final InputStream fromProvider;
        final OutputStream toProvider;

        PipePair(InputStream fromProvider, OutputStream toProvider) {
            this.fromProvider = Objects.requireNonNull(fromProvider);
            this.toProvider = Objects.requireNonNull(toProvider);
        }
    }

    private final String socketName;
    private final LocalServerSocket listener;
    private final PipeOwner provider;
    private final int expectedUid;
    private final boolean allowSelfForFixture;
    private final Object lifecycle = new Object();
    private final CountDownLatch claimedOrClosed = new CountDownLatch(1);
    private LocalSocket current;
    private boolean started;
    private boolean acknowledged;
    private boolean closed;

    FoxOwnedProviderUnixBridge(FoxProviderLifecycle provider) throws IOException {
        this(launchOwner(provider), Process.myUid(), false);
    }

    static FoxOwnedProviderUnixBridge forFixture(PipeOwner provider, int uid) throws IOException {
        return new FoxOwnedProviderUnixBridge(provider, uid, true);
    }

    private FoxOwnedProviderUnixBridge(PipeOwner provider, int uid, boolean allowSelfForFixture)
            throws IOException {
        this.provider = Objects.requireNonNull(provider);
        this.expectedUid = uid;
        this.allowSelfForFixture = allowSelfForFixture;
        socketName = "dicode-fox-stream-" + UUID.randomUUID();
        try { listener = new LocalServerSocket(socketName); }
        catch (IOException | RuntimeException error) {
            closeQuietly(provider);
            throw error;
        }
    }

    private static PipeOwner launchOwner(FoxProviderLifecycle provider) {
        Objects.requireNonNull(provider);
        return new PipeOwner() {
            @Override public PipePair adopt() throws IOException {
                FoxProviderLifecycle.Pipes pipes = provider.adopt();
                return new PipePair(pipes.input(), pipes.output());
            }
            @Override public void close() { provider.close(); }
        };
    }

    String socketName() { return socketName; }

    /** Authorizes one already launched child; unclaimed generations expire. */
    void authorizeAndRun(int expectedPid, long claimTimeoutMs) throws IOException {
        if (expectedPid <= 0 || expectedUid < 0 ||
                (!allowSelfForFixture && expectedPid == Process.myPid()) || claimTimeoutMs <= 0) {
            close();
            throw unavailable();
        }
        synchronized (lifecycle) {
            if (closed || started) throw unavailable();
            started = true;
        }
        try {
            daemon("fox-unix-claim", () -> {
                try {
                    if (!claimedOrClosed.await(claimTimeoutMs, TimeUnit.MILLISECONDS)) {
                        expireClaim();
                    }
                } catch (InterruptedException stopped) {
                    Thread.currentThread().interrupt();
                    expireClaim();
                }
            });
            daemon("fox-unix-owner", () -> serve(expectedPid));
        } catch (RuntimeException error) {
            close();
            throw unavailable();
        }
    }

    private void serve(int expectedPid) {
        try {
            for (;;) {
                try (LocalSocket accepted = listener.accept()) {
                    synchronized (lifecycle) {
                        if (closed) return;
                        current = accepted;
                    }
                    try {
                        Credentials peer;
                        try { peer = accepted.getPeerCredentials(); }
                        catch (IOException rejected) { continue; }
                        if (peer == null || peer.getUid() != expectedUid || peer.getPid() != expectedPid) {
                            // No ACK, bytes, reads or adoption on unapproved peers.
                            continue;
                        }
                        servingClaimedChild(accepted);
                        return;
                    } finally {
                        synchronized (lifecycle) {
                            if (current == accepted) current = null;
                        }
                    }
                }
            }
        } catch (IOException | RuntimeException ignored) {
            // Expected on cancellation or EOF. No peer/traffic details are logged.
        } finally {
            close();
        }
    }

    private void servingClaimedChild(LocalSocket accepted) throws IOException {
        // Keep only this connection. The approved child cannot adopt twice.
        listener.close();
        synchronized (lifecycle) { if (closed) throw unavailable(); }
        PipePair pipes = provider.adopt();
        accepted.setSoTimeout(ACK_WRITE_MS);
        InputStream fromChild = accepted.getInputStream();
        OutputStream toChild = accepted.getOutputStream();
        synchronized (lifecycle) { if (closed) throw unavailable(); }
        toChild.write(ACK);
        toChild.flush();
        accepted.setSoTimeout(0);
        synchronized (lifecycle) {
            if (closed) throw unavailable();
            acknowledged = true;
        }
        claimedOrClosed.countDown();

        daemon("fox-unix-to-provider", () -> {
            try { relay(fromChild, pipes.toProvider); }
            catch (IOException | RuntimeException ignored) { }
            finally { close(); }
        });
        // Single fixed-size buffer in each direction; no stream accumulation,
        // protocol mutation, host resolution, writes to disk, or data logging.
        relay(pipes.fromProvider, toChild);
    }

    private static void relay(InputStream input, OutputStream output) throws IOException {
        byte[] buffer = new byte[BUFFER_BYTES];
        for (int n; (n = input.read(buffer)) > 0; ) {
            output.write(buffer, 0, n);
            output.flush();
        }
    }

    private void expireClaim() {
        LocalSocket socket;
        synchronized (lifecycle) {
            if (closed || acknowledged) return;
            closed = true;
            socket = current;
        }
        cleanup(socket);
    }

    @Override public void close() {
        LocalSocket socket;
        synchronized (lifecycle) {
            if (closed) return;
            closed = true;
            socket = current;
        }
        cleanup(socket);
    }

    private void cleanup(LocalSocket socket) {
        claimedOrClosed.countDown();
        closeQuietly(listener);
        if (socket != null) closeQuietly(socket);
        closeQuietly(provider);
    }

    private static void closeQuietly(Closeable closeable) {
        try { closeable.close(); }
        catch (IOException | RuntimeException ignored) { }
    }

    private static IOException unavailable() { return new IOException("Protected Fox IPC unavailable"); }

    private static void daemon(String name, Runnable work) {
        Thread thread = new Thread(work, name);
        thread.setDaemon(true);
        thread.start();
    }
}
