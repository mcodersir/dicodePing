package com.v2ray.ang.core

import com.v2ray.ang.AppConfig.GEOIP_PRIVATE
import com.v2ray.ang.AppConfig.GEOSITE_PRIVATE
import com.v2ray.ang.AppConfig.TAG_DIRECT

/**
 * Selects Android's app-owned VPN interface route shape. Excluding routes here is not a
 * firewall, a kill switch, network sharing, or verification of an imported core rule.
 */
internal object AndroidLanRoutingPolicy {
    enum class Decision(val excludeLocalRoutes: Boolean) {
        ForcedBypass(true),
        ForcedTunnel(false),
        AutoPrivateRule(true),
        AutoNoPrivateRule(false),
        Unavailable(false),
    }

    /** Explicit choices are independent of profile availability and never read routing rules. */
    fun resolve(preference: String?, automaticPrivateRule: () -> Boolean?): Decision = when (preference) {
        "1" -> Decision.ForcedBypass
        "2" -> Decision.ForcedTunnel
        "0" -> when (automaticPrivateRule()) {
            true -> Decision.AutoPrivateRule
            false -> Decision.AutoNoPrivateRule
            null -> Decision.Unavailable
        }
        else -> Decision.Unavailable
    }

    /** Preserve the existing automatic selection heuristic; this does not evaluate routing precedence. */
    fun isLegacyPrivateDirectRule(
        enabled: Boolean,
        outboundTag: String?,
        domain: List<String>?,
        ip: List<String>?,
    ): Boolean = enabled && outboundTag == TAG_DIRECT &&
        (domain?.contains(GEOSITE_PRIVATE) == true || ip?.contains(GEOIP_PRIVATE) == true)
}
