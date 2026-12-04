package com.v2ray.ang.core;

import java.io.DataOutputStream;
import java.io.IOException;
import java.io.File;
import java.util.concurrent.atomic.AtomicInteger;
import static com.v2ray.ang.core.FoxProviderLifecycle.*;

/** No external network or Android SDK needed: starts an actual local child Java process. */
public final class FoxProviderLifecycleTest {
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

    public static void main(String[] args) throws Exception {
        if (args.length != 0) {
            if ("stalled".equals(args[0])) { Thread.sleep(5000); return; }
            DataOutputStream signal = new DataOutputStream(System.out);
            signal.writeInt("bad".equals(args[0]) ? 0x1234 : MAGIC);
            // Local JVM fixture has ProcessHandle; the Android production
            // app never depends on it. Android's native child uses getpid.
            signal.writeInt(Integer.parseInt(java.lang.management.ManagementFactory.getRuntimeMXBean()
                .getName().split("@")[0]));
            signal.flush();
            if (System.in.read() != GO) return;
            signal.writeByte(READY);
            signal.flush();
            if (!"crash".equals(args[0])) System.in.read();
            return;
        }
        Process child = fixture("healthy");
        BrokerFixture owner = new BrokerFixture();
        try (FoxProviderLifecycle e = FoxProviderLifecycle.await(child, owner, 1, 2000)) {
            verify(owner.pid.get() > 1 && e.isAlive());
        }
        verify(!child.isAlive() && owner.closed.get() == 1);
        for (String mode : new String[]{"bad", "stalled"}) {
            child = fixture(mode);
            owner = new BrokerFixture();
            try {
                FoxProviderLifecycle.await(child, owner, 1, 250);
                throw new AssertionError("broken or stalled child passed readiness");
            } catch (IOException expected) {
                verify(!child.isAlive() && owner.closed.get() == 1);
            }
        }
        final Process interruptedChild = fixture("stalled");
        final BrokerFixture interruptedBroker = new BrokerFixture();
        final java.util.concurrent.atomic.AtomicBoolean canceled = new java.util.concurrent.atomic.AtomicBoolean();
        Thread startup = new Thread(() -> {
            try { FoxProviderLifecycle.await(interruptedChild, interruptedBroker, 1, 2000); }
            catch (InterruptedException stopped) { canceled.set(true); }
            catch (IOException unexpected) { throw new AssertionError(unexpected); }
        });
        startup.start();
        startup.interrupt();
        startup.join(2000);
        verify(canceled.get() && !interruptedChild.isAlive() && interruptedBroker.closed.get() == 1);

        child = fixture("crash");
        owner = new BrokerFixture();
        try {
            FoxProviderLifecycle e = FoxProviderLifecycle.await(child, owner, 1, 2000);
            for (int i = 0; i < 80 && e.isAlive(); i++) Thread.sleep(10);
            verify(!e.isAlive());
            e.close();
        } catch (IOException alreadyExited) { }
        for (int i = 0; i < 80 && owner.closed.get() == 0; i++) Thread.sleep(10);
        verify(!child.isAlive() && owner.closed.get() == 1);
        System.out.println("PASS private provider launch protocol, PID, readiness, stop, timeout and exit cleanup");
    }
}
