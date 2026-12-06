package com.v2ray.ang.core;

import java.io.DataInputStream;
import java.io.DataOutputStream;
import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;
import static com.v2ray.ang.core.FoxProviderLifecycle.*;

public final class FoxProviderLifecycleTest {
    private static final int OPEN = 0x50, DATA = 0x51, READY = 0x45;
    private static final byte[] ROUTE = "fox.fixture.test:443".getBytes(StandardCharsets.US_ASCII);

    private static void verify(boolean allowed) {
        if (!allowed) throw new AssertionError("lifecycle invariant failed");
    }

    private static Process fixture(String mode) throws IOException {
        String java = new File(System.getProperty("java.home"),"bin/java").getAbsolutePath();
        return new ProcessBuilder(java, "-cp", System.getProperty("java.class.path"),
                FoxProviderLifecycleTest.class.getName(), mode).start();
    }

    private static final class BrokerFixture implements Broker {
        private final AtomicInteger pid = new AtomicInteger();
        private final AtomicInteger closed = new AtomicInteger();
        @Override public void authorizeAndRun(int child) { verify(pid.compareAndSet(0, child)); }
        @Override public void close() { verify(closed.incrementAndGet() == 1); }
    }

    private static byte[] readFrame(DataInputStream in, int tag) throws IOException {
        verify(in.readUnsignedByte() == tag);
        int size = in.readUnsignedShort();
        verify(size > 0 && size <= 16384);
        byte[] response = new byte[size];
        in.readFully(response);
        return response;
    }

    private static void writeFrame(DataOutputStream out, int tag, byte[] payload) throws IOException {
        out.writeByte(tag);
        out.writeShort(payload.length);
        out.write(payload);
        out.flush();
    }

    private static void runChild(String mode) throws Exception {
        if ("stalled".equals(mode)) { Thread.sleep(5000); return; }
        DataOutputStream signal = new DataOutputStream(System.out);
        signal.writeInt("bad".equals(mode) ? 0x1234 : MAGIC);
        // The JVM fixture reports its PID through its locally owned stdout.
        // Android's native child uses getpid; the app never calls Process.pid.
        signal.writeInt(Integer.parseInt(java.lang.management.ManagementFactory.getRuntimeMXBean()
                .getName().split("@")[0]));
        signal.flush();
        DataInputStream input = new DataInputStream(System.in);
        if (input.read() != GO) return;
        if ("crash".equals(mode)) return;
        if ("unclaimed".equals(mode)) { verify(input.read() == -1); return; }
        verify(java.util.Arrays.equals(ROUTE, readFrame(input, OPEN)));
        if ("blocked".equals(mode)) { Thread.sleep(5000); return; }
        signal.writeByte(READY);
        // Flush READY and trailing DATA together. The startup reader must not
        // consume any of these bytes and cannot have closed the child output.
        writeFrame(signal, DATA, new byte[]{1, 2, 3});
        byte[] outgoing = readFrame(input, DATA);
        writeFrame(signal, DATA, outgoing);
        verify(input.read() == -1);
    }

    private static void exited(Process child, BrokerFixture owner) throws Exception {
        verify(child.waitFor(2, TimeUnit.SECONDS));
        for (int i = 0; i < 80 && owner.closed.get() == 0; i++) Thread.sleep(10);
        verify(!child.isAlive() && owner.closed.get() == 1);
    }

    public static void main(String[] args) throws Exception {
        if (args.length != 0) { runChild(args[0]); return; }

        Process child = fixture("healthy");
        BrokerFixture owner = new BrokerFixture();
        try (FoxProviderLifecycle e = FoxProviderLifecycle.initialize(child, owner, 1, 2000, 1000);
                FoxProviderLifecycle.Pipes pipes = e.adopt()) {
            verify(owner.pid.get() > 1 && e.isAlive());
            try { e.adopt(); throw new AssertionError("second adopter accepted"); }
            catch (IOException expected) { }
            DataInputStream in = new DataInputStream(pipes.input());
            DataOutputStream out = new DataOutputStream(pipes.output());
            writeFrame(out, OPEN, ROUTE);
            verify(in.readUnsignedByte() == READY);
            verify(java.util.Arrays.equals(readFrame(in, DATA), new byte[]{1, 2, 3}));
            writeFrame(out, DATA, new byte[]{4, 5, 6, 9});
            verify(java.util.Arrays.equals(readFrame(in, DATA), new byte[]{4, 5, 6, 9}));
        }
        exited(child, owner);

        for (String mode : new String[]{"bad", "stalled"}) {
            child = fixture(mode);
            owner = new BrokerFixture();
            try {
                FoxProviderLifecycle.initialize(child, owner, 1, 250, 1000);
                throw new AssertionError("broken or stalled child passed initialization");
            } catch (IOException expected) { exited(child, owner); }
        }
        child = fixture("unclaimed");
        owner = new BrokerFixture();
        try (FoxProviderLifecycle unclaimed = FoxProviderLifecycle.initialize(child, owner, 1, 2000, 60)) {
            exited(child, owner);
            try { unclaimed.adopt(); throw new AssertionError("expired provider was adopted"); }
            catch (IOException expected) { }
        }
        final Process interruptedChild = fixture("stalled");
        final BrokerFixture interruptedBroker = new BrokerFixture();
        AtomicBoolean canceled = new AtomicBoolean();
        Thread startup = new Thread(() -> {
            try { FoxProviderLifecycle.initialize(interruptedChild, interruptedBroker, 1, 2000, 1000); }
            catch (InterruptedException stopped) { canceled.set(true); }
            catch (IOException unexpected) { throw new AssertionError(unexpected); }
        });
        startup.start();
        startup.interrupt();
        startup.join(2000);
        verify(canceled.get());
        exited(interruptedChild, interruptedBroker);

        child = fixture("blocked");
        owner = new BrokerFixture();
        try (FoxProviderLifecycle e = FoxProviderLifecycle.initialize(child, owner, 1, 2000, 1000);
                FoxProviderLifecycle.Pipes pipes = e.adopt()) {
            writeFrame(new DataOutputStream(pipes.output()), OPEN, ROUTE);
            AtomicBoolean released = new AtomicBoolean();
            Thread reader = new Thread(() -> {
                try { pipes.input().read(); }
                catch (IOException closed) { }
                finally { released.set(true); }
            });
            reader.start();
            pipes.close();
            reader.join(2000);
            verify(released.get());
        }
        exited(child, owner);

        child = fixture("crash");
        owner = new BrokerFixture();
        try (FoxProviderLifecycle e = FoxProviderLifecycle.initialize(child, owner, 1, 2000, 1000)) {
            exited(child, owner);
            try { e.adopt(); throw new AssertionError("exited provider was adopted"); }
            catch (IOException expected) { }
        } catch (IOException alreadyExited) { }
        exited(child, owner);
        System.out.println("PASS GO→OPEN→READY→DATA, single adoption, timeout, interruption, blocked read, and child exit");
    }
}
