package com.v2ray.ang.core;

import android.net.LocalSocket;
import android.net.LocalSocketAddress;
import android.os.Process;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import org.junit.Test;
import org.junit.runner.RunWith;

import java.io.DataInputStream;
import java.io.IOException;
import java.io.PipedInputStream;
import java.io.PipedOutputStream;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import static org.junit.Assert.*;

@RunWith(AndroidJUnit4.class)
public final class FoxOwnedProviderUnixBridgeTest {
    @Test public void actualAndroidSocketAuthorizesOwnerAndRelaysLargeFramesUnchanged() throws Exception {
        try (Fixture provider = new Fixture();
                FoxOwnedProviderUnixBridge owner = FoxOwnedProviderUnixBridge.forFixture(provider, Process.myUid())) {
            assertTrue(owner.socketName().matches("dicode-fox-stream-[a-f0-9-]{36}"));
            owner.authorizeAndRun(Process.myPid(), 2500);
            try (LocalSocket fox = connect(owner)) {
                DataInputStream foxInput = new DataInputStream(fox.getInputStream());
                assertEquals(0x46, foxInput.readUnsignedByte());
                assertEquals(1, provider.adoptions.get());
                // Bigger than one relay buffer in both directions. Frame-like
                // bytes must neither be interpreted nor changed by this bridge.
                byte[] up = payload(35_000, 0x50);
                byte[] down = payload(39_000, 0x51);
                fox.getOutputStream().write(up);
                fox.getOutputStream().flush();
                assertArrayEquals(up, readWithDeadline(provider.toProvider, up.length));
                provider.fromProvider.write(down);
                provider.fromProvider.flush();
                byte[] echoed = new byte[down.length];
                foxInput.readFully(echoed);
                assertArrayEquals(down, echoed);
                try (LocalSocket second = new LocalSocket()) {
                    try {
                        second.connect(new LocalSocketAddress(owner.socketName(), LocalSocketAddress.Namespace.ABSTRACT));
                        fail("one-shot listener still open");
                    } catch (IOException expected) { }
                }
            }
            assertTrue(provider.closed.await(2, TimeUnit.SECONDS));
            assertEquals(1, provider.closeCalls.get());
        }
    }

    @Test public void wrongKernelPidOrUidCannotAdoptOrReceiveAck() throws Exception {
        int[][] mismatches = {
                {Process.myUid(), Process.myPid() + 1},
                {Process.myUid() + 1, Process.myPid()},
        };
        for (int[] claim : mismatches) {
            try (Fixture provider = new Fixture();
                    FoxOwnedProviderUnixBridge owner = FoxOwnedProviderUnixBridge.forFixture(provider, claim[0])) {
                owner.authorizeAndRun(claim[1], 1200);
                try (LocalSocket wrong = connect(owner)) {
                    try { assertEquals(-1, wrong.getInputStream().read()); }
                    catch (IOException rejected) { }
                }
                assertEquals(0, provider.adoptions.get());
                assertTrue(provider.closed.await(2, TimeUnit.SECONDS));
                assertEquals(1, provider.closeCalls.get());
            }
        }
    }

    @Test public void deadlineAndCancellationCloseProviderWithoutASecondClaim() throws Exception {
        try (Fixture provider = new Fixture();
                FoxOwnedProviderUnixBridge owner = FoxOwnedProviderUnixBridge.forFixture(provider, Process.myUid())) {
            owner.authorizeAndRun(Process.myPid(), 70);
            assertTrue(provider.closed.await(2, TimeUnit.SECONDS));
            assertEquals(0, provider.adoptions.get());
        }

        try (Fixture provider = new Fixture()) {
            FoxOwnedProviderUnixBridge owner = FoxOwnedProviderUnixBridge.forFixture(provider, Process.myUid());
            try {
                owner.authorizeAndRun(Process.myPid(), 2000);
                try (LocalSocket fox = connect(owner)) {
                    assertEquals(0x46, fox.getInputStream().read());
                    owner.close();
                    try { assertEquals(-1, fox.getInputStream().read()); }
                    catch (IOException closed) { }
                    assertTrue(provider.closed.await(2, TimeUnit.SECONDS));
                    assertEquals(1, provider.adoptions.get());
                    assertEquals(1, provider.closeCalls.get());
                }
            } finally { owner.close(); }
        }
    }

    private static LocalSocket connect(FoxOwnedProviderUnixBridge owner) throws IOException {
        LocalSocket socket = new LocalSocket();
        try {
            socket.connect(new LocalSocketAddress(owner.socketName(), LocalSocketAddress.Namespace.ABSTRACT));
            socket.setSoTimeout(2500);
            return socket;
        } catch (IOException error) {
            socket.close();
            throw error;
        }
    }

    private static byte[] readWithDeadline(PipedInputStream input, int size) throws Exception {
        long end = System.nanoTime() + TimeUnit.SECONDS.toNanos(2);
        while (input.available() < size && System.nanoTime() < end) Thread.sleep(5);
        assertEquals(size, input.available());
        byte[] bytes = new byte[size];
        new DataInputStream(input).readFully(bytes);
        return bytes;
    }

    private static byte[] payload(int size, int first) {
        byte[] result = new byte[size];
        result[0] = (byte) first;
        for (int i = 1; i < size; i++) result[i] = (byte) (i * 13);
        return result;
    }

    private static final class Fixture implements FoxOwnedProviderUnixBridge.PipeOwner {
        final PipedInputStream toProvider = new PipedInputStream(64 * 1024);
        final PipedInputStream bridgeReceive = new PipedInputStream(64 * 1024);
        final PipedOutputStream fromProvider = new PipedOutputStream(bridgeReceive);
        final PipedOutputStream bridgeSend = new PipedOutputStream(toProvider);
        final AtomicInteger adoptions = new AtomicInteger();
        final AtomicInteger closeCalls = new AtomicInteger();
        final CountDownLatch closed = new CountDownLatch(1);
        Fixture() throws IOException { }

        @Override public FoxOwnedProviderUnixBridge.PipePair adopt() throws IOException {
            if (!adoptions.compareAndSet(0, 1)) throw new IOException("already adopted");
            return new FoxOwnedProviderUnixBridge.PipePair(bridgeReceive, bridgeSend);
        }

        @Override public void close() throws IOException {
            if (closeCalls.incrementAndGet() != 1) return;
            try {
                fromProvider.close();
                bridgeSend.close();
                bridgeReceive.close();
                toProvider.close();
            } finally { closed.countDown(); }
        }
    }
}
