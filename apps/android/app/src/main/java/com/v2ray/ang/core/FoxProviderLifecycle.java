package com.v2ray.ang.core;

import java.io.Closeable;
import java.io.DataInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.atomic.AtomicBoolean;

/** A private child process protocol. Its streams are inherited, not a local listening port. */
final class FoxProviderLifecycle implements Closeable {
    interface Broker extends Closeable { void authorizeAndRun(int pid) throws IOException; }
    static final int MAGIC = 0x44504631,
            GO = 0x44, READY = 0x45;

    private final Process child;
    private final Broker broker;
    private final AtomicBoolean closed = new AtomicBoolean();
    private final OutputStream childControl;

    private FoxProviderLifecycle(Process child, Broker broker) {
        this.child = child;
        this.broker = broker;
        this.childControl = child.getOutputStream();
    }

    /** Called on a worker; on failure or interruption neither child nor broker survives. */
    static FoxProviderLifecycle await(Process child, Broker broker, int ownerPid, long timeoutMs)
            throws IOException, InterruptedException {
        FoxProviderLifecycle generation = new FoxProviderLifecycle(child, broker);
        boolean success = false;
        FutureTask<Void> ready = new FutureTask<>(() -> {
            try (DataInputStream signal = new DataInputStream(child.getInputStream())) {
                if (signal.readInt() != MAGIC) throw new IOException("Unexpected Fox provider protocol");
                int pid = signal.readInt();
                if (pid <= 0 || pid == ownerPid || !child.isAlive() || generation.closed.get()) {
                    throw new IOException("Fox provider did not report a live child identity");
                }
                // VpnService's descriptor receiver checks this exact kernel peer PID and UID.
                broker.authorizeAndRun(pid);
                generation.childControl.write(GO);
                generation.childControl.flush();
                if (signal.readUnsignedByte() != READY || !child.isAlive() || generation.closed.get()) {
                    throw new IOException("Protected Fox provider did not become ready");
                }
            }
            return null;
        });
        Thread reader = new Thread(ready, "fox-provider-start");
        reader.setDaemon(true);
        reader.start();
        try {
            ready.get(timeoutMs, TimeUnit.MILLISECONDS);
            Thread watcher = new Thread(() -> {
                try { child.waitFor(); }
                catch (InterruptedException error) { Thread.currentThread().interrupt(); }
                finally { generation.close(); }
            }, "fox-provider-exit");
            watcher.setDaemon(true);
            watcher.start();
            if (!generation.isAlive()) throw new IOException("Fox provider exited after readiness");
            success = true;
            return generation;
        } catch (ExecutionException | TimeoutException error) {
            throw new IOException("Protected Fox provider startup failed");
        } finally {
            if (!success) {
                generation.close();
                ready.cancel(true);
            }
        }
    }

    boolean isAlive() { return !closed.get() && child.isAlive(); }

    @Override public void close() {
        if (!closed.compareAndSet(false, true)) return;
        // Revoke authorization FIRST, then allow an orderly child stop by EOF.
        try { broker.close(); } catch (IOException ignored) { }
        try { childControl.close(); } catch (IOException ignored) { }
        try {
            if (child.isAlive() && !child.waitFor(250, TimeUnit.MILLISECONDS)) {
                child.destroyForcibly();
                child.waitFor(350, TimeUnit.MILLISECONDS);
            }
            // Avoid closing a buffered stream before killing a blocked reader.
        } catch (InterruptedException error) {
            if (child.isAlive()) child.destroyForcibly();
            Thread.currentThread().interrupt();
        }
    }
}
