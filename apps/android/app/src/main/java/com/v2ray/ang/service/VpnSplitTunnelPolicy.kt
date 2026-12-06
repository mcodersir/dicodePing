package com.v2ray.ang.service

internal enum class VpnSplitMode { Disabled, AllowSelected, BypassSelected }

/** Daemon-owned receipt for the specific builder accepted by Android; never keeps package names. */
internal data class AppliedVpnSplitTunnel(
    val mode: VpnSplitMode,
    val appliedApps: Int,
    val unavailableApps: Int,
) {
    val hasAppExceptions: Boolean get() = appliedApps > 0
}

internal class VpnSplitPolicyRejected(reason: String) : IllegalStateException(reason)

/** Immutable selection for both attempts in one VPN start, even if the UI edits settings meanwhile. */
internal class VpnSplitTunnelPolicy(
    private val selfPackage: String,
    private val mode: VpnSplitMode,
    apps: Set<String>,
) {
    private val selected = apps.filterNot { it == selfPackage }.toList()

    fun configure(
        allow: (String) -> Boolean,
        disallow: (String) -> Boolean,
    ): Configured {
        var applied = 0
        var unavailable = 0
        if (mode != VpnSplitMode.AllowSelected && !disallow(selfPackage)) {
            throw VpnSplitPolicyRejected("VPN app exclusion unavailable")
        }
        if (mode != VpnSplitMode.Disabled) {
            for (app in selected) {
                val added = when (mode) {
                    VpnSplitMode.AllowSelected -> allow(app)
                    VpnSplitMode.BypassSelected -> disallow(app)
                    VpnSplitMode.Disabled -> error("Disabled policy never edits selected apps")
                }
                if (added) applied++ else unavailable++
            }
        }
        if (mode == VpnSplitMode.AllowSelected && applied == 0) {
            // With no accepted allow entries Android's fresh Builder would route all apps.
            throw VpnSplitPolicyRejected("No selected app is available for VPN access")
        }
        if (mode == VpnSplitMode.BypassSelected && unavailable > 0) {
            // Do not widen captured traffic if a requested exclusion cannot be installed.
            throw VpnSplitPolicyRejected("A selected VPN app exclusion is unavailable")
        }
        return Configured(AppliedVpnSplitTunnel(mode, applied, unavailable))
    }

    internal class Configured(private val outcome: AppliedVpnSplitTunnel) {
        /** Return a receipt only alongside a real non-null interface from this very builder. */
        fun <T : Any> establish(openInterface: () -> T?): Pair<T, AppliedVpnSplitTunnel> =
            checkNotNull(openInterface()) { "VPN interface was not established" } to outcome
    }
}
