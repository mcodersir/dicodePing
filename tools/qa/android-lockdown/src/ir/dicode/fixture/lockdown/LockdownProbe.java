package ir.dicode.fixture.lockdown;

import android.app.Instrumentation;
import android.app.admin.DevicePolicyManager;
import android.content.ComponentName;
import android.content.Context;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.os.Build;
import android.os.Bundle;
import java.io.DataInputStream;
import java.io.IOException;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.Collections;
import java.util.Set;

public final class LockdownProbe extends Instrumentation {
    private static final String VPN = "ir.dicode.ping.fdroid";
    private Bundle arguments;

    @Override public void onCreate(Bundle args) {
        super.onCreate(args);
        arguments = args;
        start();
    }

    @Override public void onStart() {
        Bundle report = new Bundle();
        try {
            String phase = arguments.getString("phase", "");
            Context ctx = getTargetContext();
            check("yes".equals(arguments.getString("isolated")), "isolated-emulator acknowledgement missing");
            check(Build.FINGERPRINT.contains("generic") || Build.FINGERPRINT.contains("emulator")
                || Build.HARDWARE.startsWith("ranchu"), "not an Android emulator");
            check(Build.VERSION.SDK_INT >= 29, "Android policy getters unavailable");
            DevicePolicyManager dpm = ctx.getSystemService(DevicePolicyManager.class);
            ComponentName admin = new ComponentName(ctx, FixtureAdmin.class);
            check(dpm != null && dpm.isDeviceOwnerApp(ctx.getPackageName()), "fixture is not device owner");
            if ("clear".equals(phase)) {
                String installedPolicy = dpm.getAlwaysOnVpnPackage(admin);
                if (VPN.equals(installedPolicy)) {
                    dpm.setAlwaysOnVpnPackage(admin, null, false, Collections.emptySet());
                }
                // Refuse to clear an unrelated policy, or one we cannot identify.
                noPolicy(dpm, admin);
            } else {
                check(ctx.getApplicationInfo().uid != ctx.getPackageManager().getApplicationInfo(VPN, 0).uid,
                    "probe UID must not be the VPN UID");
                if ("enroll".equals(phase)) {
                    noPolicy(dpm, admin);
                    dpm.setAlwaysOnVpnPackage(admin, VPN, true, Collections.emptySet());
                    requirePolicy(dpm, admin);
                } else if ("baseline".equals(phase) || "restored".equals(phase) || "blocked".equals(phase)) {
                    boolean blocked = "blocked".equals(phase);
                    int port = Integer.parseInt(arguments.getString("port", ""));
                    String challenge = arguments.getString("challenge", "");
                    check(port >= 1024 && port <= 65535 && challenge.matches("[a-f0-9]{32}"),
                        "fixed owned endpoint challenge invalid");
                    for (int i = 0; i < (blocked ? 3 : 1); ++i) {
                        if (blocked) requirePolicy(dpm, admin); else noPolicy(dpm, admin);
                        noVpnTransport(ctx);
                        probe(port, challenge, blocked);
                        noVpnTransport(ctx);
                        if (blocked) requirePolicy(dpm, admin); else noPolicy(dpm, admin);
                    }
                } else {
                    throw new IllegalStateException("unknown phase");
                }
            }
            report.putString("result", "PASS " + phase);
            finish(-1, report);
        } catch (Exception problem) {
            report.putString("result", "FAIL " + problem.getClass().getSimpleName() + ": " + problem.getMessage());
            finish(0, report);
        }
    }

    private static void noPolicy(DevicePolicyManager dpm, ComponentName admin) {
        check(dpm.getAlwaysOnVpnPackage(admin) == null && !dpm.isAlwaysOnVpnLockdownEnabled(admin),
            "another VPN policy is present");
    }

    private static void requirePolicy(DevicePolicyManager dpm, ComponentName admin) {
        Set<String> allowlist = dpm.getAlwaysOnVpnLockdownWhitelist(admin);
        check(VPN.equals(dpm.getAlwaysOnVpnPackage(admin)) && dpm.isAlwaysOnVpnLockdownEnabled(admin)
            && allowlist != null && allowlist.isEmpty(), "exact DicodePing lockdown policy not present");
    }

    @SuppressWarnings("deprecation") // enumerate all networks available to this probe, not just its default
    private static void noVpnTransport(Context ctx) {
        ConnectivityManager cm = ctx.getSystemService(ConnectivityManager.class);
        check(cm != null, "connectivity manager unavailable");
        for (Network network : cm.getAllNetworks()) {
            NetworkCapabilities caps = cm.getNetworkCapabilities(network);
            check(caps == null || !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN),
                "VPN transport is still present; cannot claim absent-tunnel enforcement");
        }
    }

    private static void probe(int port, String token, boolean expectBlock) throws IOException {
        // Emulator's alias for its own host loopback; never use guest loopback, DNS, a proxy, or Network.bindSocket.
        InetAddress owned = InetAddress.getByAddress(new byte[] {10, 0, 2, 2});
        try (Socket socket = new Socket()) {
            try {
                socket.connect(new InetSocketAddress(owned, port), 1_500);
            } catch (IOException failure) {
                if (expectBlock) return;
                throw failure;
            }
            check(!expectBlock, "socket connected while owned endpoint should be blocked");
            socket.setSoTimeout(1_500);
            byte[] expected = token.getBytes(StandardCharsets.US_ASCII);
            socket.getOutputStream().write(expected);
            byte[] reply = new byte[expected.length];
            new DataInputStream(socket.getInputStream()).readFully(reply);
            check(Arrays.equals(reply, expected), "owned host challenge mismatch");
        }
    }

    private static void check(boolean valid, String reason) {
        if (!valid) throw new IllegalStateException(reason);
    }
}
