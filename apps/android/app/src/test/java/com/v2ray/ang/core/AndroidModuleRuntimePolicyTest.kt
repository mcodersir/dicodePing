package com.v2ray.ang.core

import com.google.gson.JsonParser
import com.v2ray.ang.dto.V2rayConfig.RoutingBean.RulesBean
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import com.v2ray.ang.core.AndroidManagedModules as Modules

class AndroidModuleRuntimePolicyTest {
    @Test fun generatedRoutesRetainLegacyPolicyIncludingAlreadyOptedInRoot() {
        for (mode in listOf(Modules.Mode.Vpn, Modules.Mode.ProxyOnly, Modules.Mode.Root)) {
            val scope = Modules.Scope(0, mode, Modules.PathKind.GeneratedXray, blockRouteAvailable = true)
            for (mask in 0..7) {
                val values = Modules.Values(mask and 1 != 0, mask and 2 != 0, mask and 4 != 0)
                val legacy = ConnectionAdBlock.plan(values.ads, ConnectionAdBlock.ProfilePath.BuiltInXray, values.trackers, values.udp443)
                assertEquals(legacy, AndroidModuleRuntimePolicy.generatedXray(scope, Modules.Snapshot(0, values)))
            }
        }
    }

    @Test fun generatedUdp443TreatsOnlyAnUnconditionalFirstRuleAsSufficient() {
        val fallback = RulesBean(network = "tcp,udp", outboundTag = "proxy")
        val unconditional = RulesBean(network = "udp", port = "443", outboundTag = "block")
        for (conditional in listOf(
            unconditional.copy(sourcePort = "62000"),
            unconditional.copy(source = listOf("127.0.0.1")),
            unconditional.copy(protocol = listOf("quic")),
            unconditional.copy(inboundTag = listOf("socks")),
        )) {
            val rules = mutableListOf(conditional, fallback)
            AndroidModuleRuntimePolicy.prioritizeGeneratedUdp443Block(rules, "block")
            assertEquals(listOf(unconditional, conditional, fallback), rules)
            AndroidModuleRuntimePolicy.prioritizeGeneratedUdp443Block(rules, "block")
            assertEquals(listOf(unconditional, conditional, fallback), rules)
        }
    }

    @Test fun generatedUdp443MovesExistingRuleAheadOfPassWithoutDuplicatingOrReorderingOthers() {
        val pass = RulesBean(network = "tcp,udp", outboundTag = "proxy")
        val unrelated = RulesBean(network = "tcp", port = "443", outboundTag = "direct")
        val unconditional = RulesBean(network = "udp", port = "443", outboundTag = "block")
        val rules = mutableListOf(pass, unconditional, unrelated)
        AndroidModuleRuntimePolicy.prioritizeGeneratedUdp443Block(rules, "block")
        assertEquals(listOf(unconditional, pass, unrelated), rules)
        assertSame(unconditional, rules.first())
    }

    @Test fun foxBridgeDoesNotDuplicateOrLiftUnconditionalUdpRule() {
        val bridge = JsonParser.parseString("""{"outbounds":[{"tag":"block","protocol":"blackhole"}],"routing":{"rules":[{"type":"field","network":"udp","port":"443","outboundTag":"block"}]}}""").asJsonObject
        val before = bridge.deepCopy()
        val scope = Modules.Scope(0, Modules.Mode.Vpn, Modules.PathKind.ManagedFoxBridge, blockRouteAvailable = true, udp443AlreadyEnforced = true)
        val udpOnly = Modules.Snapshot(0, Modules.Values(udp443 = true))
        assertEquals(Modules.Outcome.AlreadyEnforced, Modules.capability(scope, Modules.Module.Udp443))
        assertNull(AndroidModuleRuntimePolicy.managedFoxCopy(scope, udpOnly, bridge, "block"))
        val withAds = udpOnly.copy(values = udpOnly.values.copy(ads = true))
        val generated = AndroidModuleRuntimePolicy.managedFoxCopy(scope, withAds, bridge, "block")!!
        assertEquals(2, generated.config.getAsJsonObject("routing").getAsJsonArray("rules").size())
        assertEquals(before, bridge)
        for (unsafe in listOf(Modules.PathKind.ImportedJson, Modules.PathKind.Measurement, Modules.PathKind.ProxyChain)) {
            assertNull(AndroidModuleRuntimePolicy.managedFoxCopy(scope.copy(path = unsafe), withAds, bridge, "block"))
            assertNull(AndroidModuleRuntimePolicy.generatedXray(scope.copy(path = unsafe), withAds))
        }
    }

    @Test fun managedFoxReceiptTracksIndependentNewDomainRulesNotMatchingExistingRows() {
        val scope = Modules.Scope(0, Modules.Mode.Vpn, Modules.PathKind.ManagedFoxBridge,
            blockRouteAvailable = true, udp443AlreadyEnforced = true)
        val bridge = JsonParser.parseString("""{"outbounds":[{"tag":"block","protocol":"blackhole"}],"dns":{},"routing":{"rules":[
            {"type":"field","network":"udp","port":"443","outboundTag":"block"},
            {"type":"field","domain":["domain:app-measurement.com"],"outboundTag":"block"},
            {"type":"field","domain":["domain:doubleclick.net"],"outboundTag":"block"}
        ]}}""").asJsonObject
        val before = bridge.deepCopy()
        val previousRules = before.getAsJsonObject("routing").getAsJsonArray("rules").toList()
        for ((ads, trackers) in listOf(true to false, false to true, true to true)) {
            val values = Modules.Values(ads = ads, trackers = trackers, udp443 = true, postConnectCheck = true)
            val built = AndroidModuleRuntimePolicy.managedFoxCopy(scope, Modules.Snapshot(0, values), bridge, "block")!!
            val emitted = built.config.getAsJsonObject("routing").getAsJsonArray("rules").toList()
            assertEquals(previousRules, emitted.drop(1))
            val domains = emitted.first().asJsonObject.getAsJsonArray("domain").map { it.asString }
            val expected = ((if (ads) ConnectionAdBlock.adFamilies else emptyList()) +
                (if (trackers) ConnectionAdBlock.trackerFamilies else emptyList())).map { "domain:$it" }
            assertEquals(expected, domains)
            assertEquals(domains, built.insertedDomains)
            val evidence = AndroidModuleLifecycle514.Evidence.forManagedFoxBridge(scope, values, built)
            assertEquals(values, evidence.requestedModuleValues)
            assertEquals(ads, evidence.appliedModuleValues.ads)
            assertEquals(trackers, evidence.appliedModuleValues.trackers)
            assertTrue(evidence.omittedDomainRules.isEmpty())
        }
        assertEquals(before, bridge)
    }

    @Test fun managedFoxNoOpNeverCreditsExistingAdvertisementRulesAndRootKeepsLegacyCopy() {
        val scope = Modules.Scope(0, Modules.Mode.Vpn, Modules.PathKind.ManagedFoxBridge, blockRouteAvailable = true)
        val values = Modules.Values(ads = true, trackers = true)
        val snapshot = Modules.Snapshot(0, values)
        val wrongOutbound = """{"outbounds":[{"tag":"block","protocol":"freedom"}],"routing":{"rules":[
            {"type":"field","domain":["domain:doubleclick.net","domain:app-measurement.com"],"outboundTag":"block"}
        ]}}"""
        for (invalid in listOf(wrongOutbound, """{"outbounds":[{"tag":"block","protocol":"blackhole"}],"routing":{}}""")) {
            val bridge = JsonParser.parseString(invalid).asJsonObject
            val before = bridge.deepCopy()
            val receipt = AndroidModuleRuntimePolicy.managedFoxCopy(scope, snapshot, bridge, "block")
            assertNull(receipt)
            val verified = AndroidModuleLifecycle514.Evidence.forManagedFoxBridge(scope, values, receipt)
            assertFalse(verified.appliedModuleValues.ads)
            assertFalse(verified.appliedModuleValues.trackers)
            assertEquals(setOf(Modules.Module.Ads, Modules.Module.Trackers), verified.omittedDomainRules)
            assertEquals(before, bridge)
        }
        val root = scope.copy(mode = Modules.Mode.Root)
        val valid = JsonParser.parseString(wrongOutbound.replace("freedom", "blackhole")).asJsonObject
        val receipt = AndroidModuleRuntimePolicy.managedFoxCopy(root, snapshot, valid, "block")!!
        assertNotEquals(valid, receipt.config)
        assertTrue(receipt.insertedDomains.isEmpty())
        assertFalse(AndroidModuleLifecycle514.Evidence.forManagedFoxBridge(root, values, receipt).appliedModuleValues.ads)
    }

    @Test fun changesInLegacySettingsRemainLiveAndOptionalDiagnosticReadsOnlyItsKey() {
        val values = mutableMapOf<String, Boolean>()
        val expected = Modules.Values()
        assertEquals(expected, AndroidModuleRuntimePolicy.snapshot { values[it] ?: false }.values)
        values[ConnectionAdBlock.SETTING] = true
        assertTrue(AndroidModuleRuntimePolicy.snapshot { values[it] ?: false }.values.ads)
        val seen = mutableListOf<String>()
        fun check() = AndroidModuleRuntimePolicy.postConnectCheck { seen += it; values[it] ?: false }
        assertFalse(check())
        values[Modules.LEGACY_DIAGNOSTIC_KEY] = true
        assertTrue(check())
        assertEquals(List(2) { Modules.LEGACY_DIAGNOSTIC_KEY }, seen)
    }
}
