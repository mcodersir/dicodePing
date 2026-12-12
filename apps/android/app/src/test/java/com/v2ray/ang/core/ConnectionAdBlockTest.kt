package com.v2ray.ang.core

import com.google.gson.JsonParser
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class ConnectionAdBlockTest {
    @Test fun defaultsOffAndNeverAppliesToImportsOrProbes() {
        ConnectionAdBlock.ProfilePath.entries.forEach { path ->
            assertNull(ConnectionAdBlock.plan(false, path))
        }
        assertNull(ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.ImportedJson))
        assertNull(ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.Measurement))
        assertEquals(
            ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.BuiltInXray),
            ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.ManagedFox),
        )
    }

    @Test fun onlyExplicitHostAndSubdomainRulesWithBothNullAddresses() {
        val plan = requireNotNull(ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.BuiltInXray))
        assertEquals(setOf(
            "domain:aax.amazon-adsystem.com", "domain:adnxs.com", "domain:ads.pubmatic.com",
            "domain:adservice.google.com", "domain:adsrvr.org", "domain:doubleclick.net",
            "domain:googleadservices.com", "domain:googlesyndication.com",
        ), plan.domainRules.toSet())
        val mediaAndLogin = listOf("youtube.com", "www.youtube.com", "youtubei.googleapis.com",
            "rr2---sn.googlevideo.com", "i.ytimg.com", "accounts.google.com", "amazon.com", "www.pubmatic.com")
        mediaAndLogin.forEach { host ->
            assertFalse(plan.domainRules.any { rule ->
                val domain = rule.removePrefix("domain:")
                host == domain || host.endsWith(".$domain")
            }, host)
        }
        assertTrue(plan.dnsHosts.values.all { it == listOf("0.0.0.0", "::") })
    }

    @Test fun trackerAndUdpOptionsAreIndependentAndLimitedToManagedProfiles() {
        val xray = ConnectionAdBlock.ProfilePath.BuiltInXray
        val trackers = requireNotNull(ConnectionAdBlock.plan(false, xray, trackers = true))
        assertTrue("domain:google-analytics.com" in trackers.domainRules)
        assertFalse("domain:doubleclick.net" in trackers.domainRules)
        assertFalse("domain:google.com" in trackers.domainRules)
        assertFalse(trackers.blockUdp443)
        val udp = requireNotNull(ConnectionAdBlock.plan(false, xray, udp443 = true))
        assertTrue(udp.blockUdp443)
        assertTrue(udp.domainRules.isEmpty())
        assertTrue(udp.dnsHosts.isEmpty())
        for (path in listOf(ConnectionAdBlock.ProfilePath.ImportedJson, ConnectionAdBlock.ProfilePath.Measurement)) {
            assertNull(ConnectionAdBlock.plan(true, path, trackers = true, udp443 = true))
        }
    }

    @Test fun foxUdpRuleOnlyBlocksUdp443EvenWithoutDnsConfiguration() {
        val config = JsonParser.parseString("""{
            "outbounds":[{"tag":"proxy","protocol":"socks"},{"tag":"block","protocol":"blackhole"}],
            "routing":{"domainStrategy":"AsIs","rules":[{"type":"field","network":"tcp,udp","outboundTag":"proxy"}]}
        }""").asJsonObject
        val existing = config.getAsJsonObject("routing").getAsJsonArray("rules").single()
        repeat(2) {
            ConnectionAdBlock.applyToManagedBridge(config, false, ConnectionAdBlock.ProfilePath.ManagedFox, "block", udp443 = true)
        }
        val rules = config.getAsJsonObject("routing").getAsJsonArray("rules")
        val block = rules.first().asJsonObject
        assertEquals(2, rules.size())
        assertEquals("udp", block.get("network").asString)
        assertEquals("443", block.get("port").asString)
        assertEquals("block", block.get("outboundTag").asString)
        assertEquals(existing, rules.last())
        assertFalse(config.has("dns"))
    }

    @Test fun preservesManagedFoxRulesAndDnsAndKeepsImportedConfigUntouched() {
        val config = JsonParser.parseString("""{
            "dns":{"servers":["https://example.invalid/dns-query"],"hosts":{"full:private.example.invalid":"192.0.2.1"}},
            "outbounds":[{"tag":"proxy","protocol":"socks"},{"tag":"block","protocol":"blackhole"}],
            "routing":{"domainStrategy":"AsIs","rules":[{"type":"field","port":"53","outboundTag":"fox-dns"},{"type":"field","network":"tcp","port":"853","outboundTag":"block"}]}
        }""").asJsonObject
        val before = config.deepCopy()
        ConnectionAdBlock.applyToManagedBridge(config, true, ConnectionAdBlock.ProfilePath.ImportedJson, "block")
        assertEquals(before, config)
        ConnectionAdBlock.applyToManagedBridge(config, false, ConnectionAdBlock.ProfilePath.ManagedFox, "block")
        assertEquals(before, config)
        ConnectionAdBlock.applyToManagedBridge(config, true, ConnectionAdBlock.ProfilePath.ManagedFox, "not-present")
        assertEquals(before, config)
        ConnectionAdBlock.applyToManagedBridge(config, true, ConnectionAdBlock.ProfilePath.ManagedFox, "block")
        val plan = requireNotNull(ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.ManagedFox))
        val rules = config.getAsJsonObject("routing").getAsJsonArray("rules")
        assertEquals("block", rules[0].asJsonObject.get("outboundTag").asString)
        assertEquals(plan.domainRules, rules[0].asJsonObject.getAsJsonArray("domain").map { it.asString })
        assertEquals(before.getAsJsonObject("routing").getAsJsonArray("rules").toList(), rules.drop(1))
        val dns = config.getAsJsonObject("dns")
        assertEquals(before.getAsJsonObject("dns").get("servers"), dns.get("servers"))
        val hosts = dns.getAsJsonObject("hosts")
        assertEquals("192.0.2.1", hosts.get("full:private.example.invalid").asString)
        assertEquals(listOf("0.0.0.0", "::"), hosts.getAsJsonArray("domain:doubleclick.net").map { it.asString })
    }

    @Test fun extraModulesApplyAllRulesAndIpv6QueryStrategyToManagedBridge() {
        val config = JsonParser.parseString("""{
            "dns":{"servers":["https://example.invalid/dns-query"]},
            "outbounds":[{"tag":"proxy","protocol":"socks"},{"tag":"direct","protocol":"freedom"},{"tag":"block","protocol":"blackhole"}],
            "routing":{"domainStrategy":"AsIs","rules":[{"type":"field","network":"tcp,udp","outboundTag":"proxy"}]}
        }""").asJsonObject
        val scope = AndroidManagedModules.Scope(
            generation = 1L,
            mode = AndroidManagedModules.Mode.Vpn,
            path = AndroidManagedModules.PathKind.ManagedFoxBridge,
            blockRouteAvailable = true,
        )
        ConnectionAdBlock.applyExtraModulesToManagedBridge(
            config,
            scope,
            ConnectionAdBlock.ExtraValues(
                threatProtection = true,
                ipv6Guard = true,
                iranRouting = true,
                lanAccess = true,
                includeGeoIpIr = true,
            ),
            blockTag = "block",
            directTag = "direct",
        )
        val rules = config.getAsJsonObject("routing").getAsJsonArray("rules").map { it.asJsonObject }
        assertTrue(rules.any { it.get("outboundTag")?.asString == "direct" && it.getAsJsonArray("domain")?.any { d -> d.asString == "domain:ir" } == true })
        assertTrue(rules.any { it.get("outboundTag")?.asString == "direct" && it.getAsJsonArray("ip")?.any { ip -> ip.asString == "geoip:ir" } == true })
        assertTrue(rules.any { it.get("outboundTag")?.asString == "direct" && it.getAsJsonArray("ip")?.any { ip -> ip.asString == "192.168.0.0/16" } == true })
        assertTrue(rules.any { it.get("outboundTag")?.asString == "block" && it.getAsJsonArray("domain")?.any { d -> d.asString == "domain:coinhive.com" } == true })
        assertTrue(rules.any { it.get("outboundTag")?.asString == "block" && it.getAsJsonArray("ip")?.any { ip -> ip.asString == "::/0" } == true })
        assertEquals("UseIPv4", config.getAsJsonObject("dns").get("queryStrategy").asString)
    }
}
