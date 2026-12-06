package com.v2ray.ang.service

import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidLanRoutingPolicy
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class VpnLanRouteAdmissionTest {
    private val publicIpv4 = AppConfig.ROUTED_IP_LIST.toList()
    private val ipv6Address = "interface IPv6 address"

    @Test
    fun forcedAndAutomaticDecisionsSendExactOrderedPlanToBothBuilderFamilies() {
        assertTrue(publicIpv4.isNotEmpty(), "IPv4 table must not be empty")
        assertFalse("0.0.0.0/0" in publicIpv4, "IPv4 bypass must not contain a default")
        for ((preference, evidence, expectedIpv4, expectedIpv6) in listOf(
            Scenario("1", false, publicIpv4, "2000::/3"),
            Scenario("2", true, listOf("0.0.0.0/0"), "::/0"),
            Scenario("0", true, publicIpv4, "2000::/3"),
            Scenario("0", false, listOf("0.0.0.0/0"), "::/0"),
            Scenario("0", null, listOf("0.0.0.0/0"), "::/0"),
            Scenario("invalid", true, listOf("0.0.0.0/0"), "::/0"),
        )) {
            val decision = AndroidLanRoutingPolicy.resolve(preference) { evidence }
            assertEquals(
                expectedIpv4,
                capture(ipv6 = false, decision = decision),
                "IPv4-only fallback: $preference/$evidence",
            )
            assertEquals(
                expectedIpv4 + listOf(ipv6Address, expectedIpv6),
                capture(ipv6 = true, decision = decision),
                "Dual-stack: $preference/$evidence",
            )
        }
    }

    private fun capture(ipv6: Boolean, decision: AndroidLanRoutingPolicy.Decision): List<String> =
        buildList {
            configureVpnLanRoutes(
                decision = decision,
                ipv6 = ipv6,
                addIpv6Address = { add(ipv6Address) },
                addRoute = { address, prefix -> add("$address/$prefix") },
            )
        }

    private data class Scenario(
        val preference: String,
        val automaticEvidence: Boolean?,
        val ipv4: List<String>,
        val ipv6: String,
    )
}
