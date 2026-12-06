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
    private static final long HELLO_TIMEOUT_MS = 3_000, ADOPTION_TIMEOUT_MS = 5_000;

    /**
     * Trusted app layer supplies the digest from the package manifest, a previously
     * known literal edge, a Fox authority and matching prevalidated literal
     * from the authenticated Fox selection, and a pre-enrolled identity.
     * Never source these values from user profiles, a remote reply, or ambient
     * process state. This code never resolves or substitutes an endpoint.
     */
    static FoxProviderLifecycle start(VpnService service, byte[] pinnedBinarySha256,
            InetAddress vettedEdge, String foxAuthority, InetAddress vettedFoxEndpoint)
            throws IOException, InterruptedException {
        int foxPort = approvedFoxPort(foxAuthority);
        if (pinnedBinarySha256 == null || pinnedBinarySha256.length != 32 ||
                !publicUnscoped(vettedEdge) || !publicUnscoped(vettedFoxEndpoint)) {
            throw new IOException("Protected Fox provider has no trusted launch configuration");
        }
        byte[] expected = pinnedBinarySha256.clone();
        File nativeRoot = new File(service.getApplicationInfo().nativeLibraryDir).getCanonicalFile();
        File executable = canonicalDirectChild(nativeRoot, PROVIDER);
        if (!executable.canExecute() || !MessageDigest.isEqual(expected, sha256(executable))) {
            throw new IOException("Protected Fox provider integrity check failed");
        }
        // WARP identity credentials must never enter Android cloud or device backups.
        File state = canonicalDirectChild(service.getNoBackupFilesDir().getCanonicalFile(), "fox-warp-entry");
        File identity = canonicalDirectChild(state, "masque.toml");
        if (!state.isDirectory() || !identity.isFile() || !identity.canRead()) {
            throw new IOException("Protected Fox provider has no enrolled identity");
        }

        int ownerPid = Process.myPid();
        String edge = literalSocket(vettedEdge, 443);
        String foxEndpoint = literalSocket(vettedFoxEndpoint, foxPort);
        FoxGatewayProtectBroker protect = new FoxGatewayProtectBroker(service);
        boolean handedOff = false;
        try {
            ProcessBuilder launch = new ProcessBuilder(executable.getPath(), protect.socketName(),
                    Integer.toString(ownerPid), edge, identity.getPath(), foxAuthority, foxEndpoint);
            launch.environment().clear();
            launch.directory(state);
            // Do not feed native logs/credentials into app output. Stdout is
            // reserved for the exact protocol; stderr is discarded.
            launch.redirectError(new File("/dev/null"));
            java.lang.Process child = launch.start();
            handedOff = true;
            return FoxProviderLifecycle.initialize(child, new FoxProviderLifecycle.Broker() {
                @Override public void authorizeAndRun(int pid) throws IOException { protect.authorizeAndRun(pid); }
                @Override public void close() throws IOException { protect.close(); }
            }, ownerPid, HELLO_TIMEOUT_MS, ADOPTION_TIMEOUT_MS);
        } finally {
            if (!handedOff) protect.close();
        }
    }

    private static String literalSocket(InetAddress address, int port) {
        String literal = address.getHostAddress();
        return address instanceof Inet6Address ? "[" + literal + "]:" + port : literal + ":" + port;
    }

    private static boolean publicUnscoped(InetAddress address) {
        if (address == null || address.isAnyLocalAddress() || address.isMulticastAddress() ||
                address.isLoopbackAddress() || address.isLinkLocalAddress() || address.isSiteLocalAddress()) {
            return false;
        }
        byte[] raw = address.getAddress();
        if (address instanceof Inet6Address) {
            Inet6Address v6 = (Inet6Address) address;
            return v6.getScopeId() == 0 && v6.getScopedInterface() == null && (raw[0] & 0xE0) == 0x20;
        }
        int first = raw[0] & 0xFF, second = raw[1] & 0xFF;
        return first > 0 && first < 224 && !(first == 100 && second >= 64 && second <= 127);
    }

    private static int approvedFoxPort(String authority) throws IOException {
        if (authority == null || authority.length() > 260) throw badAuthority();
        int colon = authority.lastIndexOf(':');
        if (colon < 1) throw badAuthority();
        String host = authority.substring(0, colon);
        String port = authority.substring(colon + 1);
        if (host.length() > 253 || host.indexOf('.') < 0 ||
                (!port.equals("443") && !port.equals("2499"))) throw badAuthority();
        boolean named = false;
        for (String label : host.split("\\.", -1)) {
            if (label.isEmpty() || label.length() > 63 ||
                    label.charAt(0) == '-' || label.charAt(label.length() - 1) == '-') throw badAuthority();
            for (int i = 0; i < label.length(); i++) {
                char c = label.charAt(i);
                if (c >= 'a' && c <= 'z') named = true;
                else if (!(c >= '0' && c <= '9') && c != '-') throw badAuthority();
            }
        }
        if (!named) throw badAuthority();
        return Integer.parseInt(port);
    }

    private static IOException badAuthority() { return new IOException("Invalid protected Fox authority"); }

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
