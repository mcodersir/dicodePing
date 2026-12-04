package com.v2ray.ang.core;

import android.net.VpnService;
import android.os.Process;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.net.Inet6Address;
import java.net.InetAddress;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;

/** Launch prerequisite for future Fox-owned WARP routing; not invoked by stock Fox. */
final class FoxOwnedProviderProcess {
    private static final String PROVIDER = "libdicode_fox_owned_entry.so";
    private static final long READY_TIMEOUT_MS = 15_000;

    /**
     * Trusted app layer supplies the digest from the package manifest, a previously
     * known literal edge, and its own already-enrolled identity. Never source
     * these values from user profiles, a remote reply, or ambient process state.
     */
    static FoxProviderLifecycle start(VpnService service, byte[] pinnedBinarySha256,
            InetAddress vettedEdge) throws IOException, InterruptedException {
        if (pinnedBinarySha256 == null || pinnedBinarySha256.length != 32 || vettedEdge == null ||
                vettedEdge.isAnyLocalAddress() || vettedEdge.isMulticastAddress() ||
                vettedEdge.isLoopbackAddress() || vettedEdge.isLinkLocalAddress() ||
                (vettedEdge instanceof Inet6Address && ((Inet6Address) vettedEdge).getScopeId() != 0)) {
            throw new IOException("Protected Fox provider has no trusted launch configuration");
        }
        byte[] expected = pinnedBinarySha256.clone();
        File nativeRoot = new File(service.getApplicationInfo().nativeLibraryDir).getCanonicalFile();
        File executable = canonicalDirectChild(nativeRoot, PROVIDER);
        if (!executable.canExecute() || !MessageDigest.isEqual(expected, sha256(executable))) {
            throw new IOException("Protected Fox provider integrity check failed");
        }
        File state = canonicalDirectChild(service.getFilesDir().getCanonicalFile(), "fox-warp-entry");
        File identity = canonicalDirectChild(state, "masque.toml");
        if (!state.isDirectory() || !identity.isFile() || !identity.canRead()) {
            throw new IOException("Protected Fox provider has no enrolled identity");
        }

        int ownerPid = Process.myPid();
        String edge = vettedEdge instanceof Inet6Address
                ? "[" + vettedEdge.getHostAddress() + "]:443"
                : vettedEdge.getHostAddress() + ":443";
        FoxGatewayProtectBroker protect = new FoxGatewayProtectBroker(service);
        boolean handedOff = false;
        try {
            ProcessBuilder launch = new ProcessBuilder(executable.getPath(), protect.socketName(),
                    Integer.toString(ownerPid), edge, identity.getPath());
            launch.environment().clear();
            launch.directory(state);
            // Do not feed native logs/credentials into app output. Stdout is
            // reserved for the exact protocol; stderr is discarded.
            launch.redirectError(new File("/dev/null"));
            java.lang.Process child = launch.start();
            handedOff = true;
            return FoxProviderLifecycle.await(child, new FoxProviderLifecycle.Broker() {
                @Override public void authorizeAndRun(int pid) throws IOException { protect.authorizeAndRun(pid); }
                @Override public void close() throws IOException { protect.close(); }
            }, ownerPid, READY_TIMEOUT_MS);
        } finally {
            if (!handedOff) protect.close();
        }
    }

    private static File canonicalDirectChild(File directory, String name) throws IOException {
        File child = new File(directory, name);
        if (!child.equals(child.getCanonicalFile())) throw new IOException("Invalid protected Fox path");
        return child;
    }

    private static byte[] sha256(File file) throws IOException {
        if (!file.isFile()) throw new IOException("Protected Fox provider file is unavailable");
        try (FileInputStream in = new FileInputStream(file)) {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            byte[] buffer = new byte[32 * 1024];
            for (int n; (n = in.read(buffer)) != -1; ) digest.update(buffer, 0, n);
            return digest.digest();
        } catch (NoSuchAlgorithmException impossible) {
            throw new IOException("SHA-256 unavailable");
        }
    }
}
