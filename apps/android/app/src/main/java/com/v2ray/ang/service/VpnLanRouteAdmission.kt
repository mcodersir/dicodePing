package com.v2ray.ang.service

import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidLanRoutingPolicy

/**
 * Apply the route shape selected for this VPN builder, not the current traffic status.
 * The saved preference does not prove which routes an existing interface has. Route
 * admission alone does not test LAN traffic, firewall behavior or Android lockdown.
 */
internal fun configureVpnLanRoutes(
    decision: AndroidLanRoutingPolicy.Decision,
    ipv6: Boolean,
    addIpv6Address: () -> Unit,
    addRoute: (String, Int) -> Unit,
) {
    if (decision.excludeLocalRoutes) {
        AppConfig.ROUTED_IP_LIST.forEach {
            val addr = it.split('/')
            addRoute(addr[0], addr[1].toInt())
        }
    } else {
        addRoute("0.0.0.0", 0)
    }

    if (ipv6) {
        addIpv6Address()
        if (decision.excludeLocalRoutes) {
            addRoute("2000::", 3) // Preserve the existing IPv6 global-unicast route.
        } else {
            addRoute("::", 0)
        }
    }
}
