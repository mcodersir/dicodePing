package com.v2ray.ang.core;

import android.net.Credentials;
import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.net.VpnService;
import android.os.ParcelFileDescriptor;
import android.os.Process;
import android.system.ErrnoException;
import android.system.Os;
import android.system.OsConstants;

import java.io.Closeable;
import java.io.FileDescriptor;
import java.io.IOException;
import java.net.InetSocketAddress;
import java.util.Objects;
import java.util.UUID;
import java.util.function.IntPredicate;

/**
 * Unwired prerequisite for a trusted native Fox provider. The supervisor must
 * bind first, obtain the exact launched child PID, authorize before its first
 * socket request and close when that child exits. No existing path starts it.
 */
final class FoxGatewayProtectBroker implements Closeable {
    private final String socketName = "dicode-fox-protect-" + UUID.randomUUID();
    private final LocalServerSocket server;
    private final FoxGatewayProtectSession session;
    private final Object lifecycle = new Object();
    private LocalSocket current;
    private boolean closed;

    FoxGatewayProtectBroker(VpnService service) throws IOException {
        // CoreVpnService.vpnProtect delegates to this Android method. Do not
        // accept generic ServiceControl, whose root/proxy variants differ.
        this(Process.myUid(), Objects.requireNonNull(service)::protect);
    }

    FoxGatewayProtectBroker(int expectedUid, IntPredicate protector) throws IOException {
        session = new FoxGatewayProtectSession(expectedUid, protector);
        server = new LocalServerSocket(socketName);
    }

    String socketName() { return socketName; }

    void authorizeAndRun(int pid) throws IOException {
        if (!session.authorize(pid)) throw new IOException("Protection broker is unavailable");
        Thread worker = new Thread(this::serve, "fox-gateway-protect");
        worker.setDaemon(true);
        worker.start();
    }

    private void serve() {
        try {
            for (;;) {
                try (LocalSocket accepted = server.accept()) {
                    synchronized (lifecycle) {
                        if (closed) return;
                        current = accepted;
                    }
                    try {
                        Credentials peer = accepted.getPeerCredentials();
                        if (peer != null && session.owns(peer.getUid(), peer.getPid())) {
                            handle(accepted, peer);
                        }
                    } catch (IOException | RuntimeException ignored) {
                        // Fail closed; do not disclose descriptor or peer values.
                    } finally {
                        synchronized (lifecycle) { current = null; }
                    }
                }
            }
        } catch (IOException ignored) {
            // Closed or broken listener; there is no alternate channel.
        } finally {
            try { close(); } catch (IOException ignored) { }
        }
    }

    private void handle(LocalSocket socket, Credentials peer) throws IOException {
        socket.setSoTimeout(800);
        FileDescriptor[] rights = null;
        int reply = FoxGatewayProtectSession.DENIED;
        try {
            int request = socket.getInputStream().read();
            rights = socket.getAncillaryFileDescriptors();
            if (request == FoxGatewayProtectSession.REQUEST && rights != null && rights.length == 1
                    && isUnconnectedIpSocket(rights[0])) {
                // Both descriptors refer to the same kernel socket. Closing
                // the duplicate leaves the child's descriptor open.
                try (ParcelFileDescriptor owned = ParcelFileDescriptor.dup(rights[0])) {
                    reply = session.request(peer.getUid(), peer.getPid(), request, owned.getFd());
                }
            }
        } finally {
            if (rights != null) {
                for (FileDescriptor fd : rights) {
                    if (fd != null) {
                        try { Os.close(fd); } catch (ErrnoException ignored) { }
                    }
                }
            }
        }
        socket.getOutputStream().write(reply);
    }

    private static boolean isUnconnectedIpSocket(FileDescriptor fd) {
        try {
            if (fd == null || !(Os.getsockname(fd) instanceof InetSocketAddress)) return false;
        } catch (ErrnoException e) { return false; }
        try {
            Os.getpeername(fd);
            return false; // Too late to authorize a connected socket.
        } catch (ErrnoException e) {
            return e.errno == OsConstants.ENOTCONN;
        }
    }

    @Override public void close() throws IOException {
        session.close();
        final LocalSocket inflight;
        synchronized (lifecycle) {
            if (closed) return;
            closed = true;
            inflight = current;
        }
        try { server.close(); }
        finally { if (inflight != null) inflight.close(); }
    }
}
