package com.v2ray.ang.core;

import java.io.Closeable;
import java.io.DataInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.FutureTask;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;
import java.util.concurrent.atomic.AtomicInteger;

/** Owns one pinned child and its inherited channels, not a local listening port. */
final class FoxProviderLifecycle implements Closeable {
    interface Broker extends Closeable { void authorizeAndRun(int pid) throws IOException; }
    static final int MAGIC = 0x44504631, GO = 0x44;
    private static final int WAITING = 0, ADOPTED = 1, CLOSED = 2;

    private final Process child;
    private final Broker broker;
    private final InputStream childOutput;
    private final OutputStream childControl;
    private final AtomicInteger state = new AtomicInteger(WAITING);
    private final CountDownLatch adoption = new CountDownLatch(1);

    private FoxProviderLifecycle(Process child, Broker broker) {
        this.child = child;
        this.broker = broker;
        this.childOutput = child.getInputStream();
        this.childControl = child.getOutputStream();
    }

    /**
     * Run on a worker. Reads exactly the child identity frame, then permits the
     * kernel-checked broker and sends GO. This is not transport readiness:
     * the adopter owns OPEN, READY, data, and its own end-to-end TLS deadline.
     */
    static FoxProviderLifecycle initialize(Process child, Broker broker, int ownerPid,
            long helloTimeoutMs, long adoptionTimeoutMs) throws IOException, InterruptedException {
        FoxProviderLifecycle generation = new FoxProviderLifecycle(child, broker);
        boolean success = false;
        FutureTask<Void> hello = new FutureTask<>(() -> {
            // No reader buffering, no stream close: the next byte belongs to the adopter.
            DataInputStream signal = new DataInputStream(generation.childOutput);
            if (signal.readInt() != MAGIC) throw new IOException("Unexpected Fox provider protocol");
            int pid = signal.readInt();
            if (pid <= 0 || pid == ownerPid || !generation.isAlive()) {
                throw new IOException("Fox provider did not report a live child identity");
            }
            broker.authorizeAndRun(pid);
            if (!generation.isAlive()) throw new IOException("Fox provider exited before GO");
            generation.childControl.write(GO);
            generation.childControl.flush();
            return null;
        });
        try {
            if (ownerPid <= 0 || helloTimeoutMs <= 0 || adoptionTimeoutMs <= 0) {
                throw new IOException("Invalid Fox provider lifecycle limits");
            }
            daemon("fox-provider-hello", hello);
            hello.get(helloTimeoutMs, TimeUnit.MILLISECONDS);
            daemon("fox-provider-exit", () -> {
                try { child.waitFor(); }
                catch (InterruptedException error) { Thread.currentThread().interrupt(); }
                finally { generation.close(); }
            });
            daemon("fox-provider-adoption", () -> {
                try {
                    if (!generation.adoption.await(adoptionTimeoutMs, TimeUnit.MILLISECONDS)) {
                        generation.expireIfUnclaimed();
                    }
                } catch (InterruptedException error) {
                    Thread.currentThread().interrupt();
                    generation.expireIfUnclaimed();
                }
            });
            if (!generation.isAlive()) throw new IOException("Fox provider exited after GO");
            success = true;
            return generation;
        } catch (ExecutionException | TimeoutException error) {
            throw new IOException("Protected Fox provider initialization failed");
        } finally {
            if (!success) {
                generation.close();
                hello.cancel(true);
            }
        }
    }

    /** Single transfer of both inherited directions to the owner-side Fox bridge. */
    Pipes adopt() throws IOException {
        if (!state.compareAndSet(WAITING, ADOPTED)) {
            throw new IOException("Fox provider streams unavailable");
        }
        adoption.countDown();
        if (!isAlive()) {
            close();
            throw new IOException("Fox provider exited before stream adoption");
        }
        return new Pipes(this);
    }

    static final class Pipes implements Closeable {
        private final FoxProviderLifecycle generation;

        private Pipes(FoxProviderLifecycle generation) { this.generation = generation; }

        InputStream input() { return generation.childOutput; }
        OutputStream output() { return generation.childControl; }
        @Override public void close() { generation.close(); }
    }

    boolean isAlive() { return state.get() != CLOSED && child.isAlive(); }

    private void expireIfUnclaimed() {
        // Timeout cannot revoke a generation whose adopt CAS already won.
        if (state.compareAndSet(WAITING, CLOSED)) cleanUp();
    }

    @Override public void close() {
        if (state.getAndSet(CLOSED) != CLOSED) cleanUp();
    }

    private void cleanUp() {
        adoption.countDown();
        // Revoke authorization FIRST. Stream closes may block on a currently
        // blocked reader or writer, so never require those closes before kill.
        try { broker.close(); } catch (IOException ignored) { }
        daemon("fox-provider-stop-input", () -> closePipe(childControl));
        try {
            if (child.isAlive() && !child.waitFor(250, TimeUnit.MILLISECONDS)) {
                child.destroyForcibly();
                child.waitFor(350, TimeUnit.MILLISECONDS);
            }
        } catch (InterruptedException error) {
            if (child.isAlive()) child.destroyForcibly();
            Thread.currentThread().interrupt();
        } finally {
            daemon("fox-provider-close-output", () -> closePipe(childOutput));
        }
    }

    private static void daemon(String name, Runnable work) {
        Thread thread = new Thread(work, name);
        thread.setDaemon(true);
        thread.start();
    }

    private static void closePipe(Closeable pipe) {
        try { pipe.close(); } catch (IOException ignored) { }
    }
}
