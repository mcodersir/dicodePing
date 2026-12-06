package com.v2ray.ang.core

import com.v2ray.ang.AppConfig.GEOIP_PRIVATE
import com.v2ray.ang.AppConfig.GEOSITE_PRIVATE
import com.v2ray.ang.AppConfig.TAG_DIRECT
import com.v2ray.ang.core.AndroidLanRoutingPolicy.Decision
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class AndroidLanRoutingPolicyTest {
    @Test fun explicitChoicesNeverReadProfileOrRules() {
        assertEquals(Decision.ForcedBypass, AndroidLanRoutingPolicy.resolve("1") { error("unexpected rule read") })
        assertEquals(Decision.ForcedTunnel, AndroidLanRoutingPolicy.resolve("2") { error("unexpected rule read") })
        assertTrue(Decision.ForcedBypass.excludeLocalRoutes)
        assertFalse(Decision.ForcedTunnel.excludeLocalRoutes)
    }

    @Test fun autoSeparatesPrivateDirectMatchNoMatchAndUnreadableSource() {
        assertEquals(Decision.AutoPrivateRule, AndroidLanRoutingPolicy.resolve("0") { true })
        assertEquals(Decision.AutoNoPrivateRule, AndroidLanRoutingPolicy.resolve("0") { false })
        assertEquals(Decision.Unavailable, AndroidLanRoutingPolicy.resolve("0") { null })
        assertTrue(Decision.AutoPrivateRule.excludeLocalRoutes)
        assertFalse(Decision.AutoNoPrivateRule.excludeLocalRoutes)
        assertFalse(Decision.Unavailable.excludeLocalRoutes)
    }

    @Test fun unknownPreferenceDoesNotReadRulesOrEnableImplicitExclusion() {
        for (invalid in listOf(null, "", "00", " 1", "unknown", "3")) {
            assertEquals(Decision.Unavailable, AndroidLanRoutingPolicy.resolve(invalid) { error("unexpected rule read") })
        }
    }

    @Test fun legacyAutomaticMatchRequiresAnEnabledDirectRuleAndTheExactPrivateMarker() {
        fun match(enabled: Boolean, tag: String?, domain: List<String>? = null, ip: List<String>? = null) =
            AndroidLanRoutingPolicy.isLegacyPrivateDirectRule(enabled, tag, domain, ip)
        assertTrue(match(true, TAG_DIRECT, domain = listOf(GEOSITE_PRIVATE)))
        assertTrue(match(true, TAG_DIRECT, ip = listOf(GEOIP_PRIVATE)))
        assertFalse(match(false, TAG_DIRECT, listOf(GEOSITE_PRIVATE), listOf(GEOIP_PRIVATE)))
        assertFalse(match(true, "proxy", listOf(GEOSITE_PRIVATE), listOf(GEOIP_PRIVATE)))
        assertFalse(match(true, TAG_DIRECT, domain = listOf("x$GEOSITE_PRIVATE")))
        assertFalse(match(true, TAG_DIRECT, ip = listOf("192.168.0.0/16")))
        assertFalse(match(true, null))
    }
}
