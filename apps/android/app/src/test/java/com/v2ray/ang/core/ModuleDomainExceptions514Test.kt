package com.v2ray.ang.core

import com.google.gson.Gson
import com.google.gson.JsonParser
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.V2rayConfig
import com.v2ray.ang.dto.V2rayConfig.RoutingBean.RulesBean
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.nio.file.Files
import java.nio.file.Path
import com.v2ray.ang.core.AndroidManagedModules as Modules
import com.v2ray.ang.core.ModuleDomainExceptions514.Families
import com.v2ray.ang.core.ModuleDomainExceptions514.Revision

class ModuleDomainExceptions514Test {
    @TempDir lateinit var directory: Path
    private val vpn = Modules.Scope(0, Modules.Mode.Vpn, Modules.PathKind.GeneratedXray, blockRouteAvailable = true)
    private val filters = Modules.Values(ads = true, trackers = true)
    private val canonical = listOf(
        "aax.amazon-adsystem.com", "adnxs.com", "ads.pubmatic.com", "adservice.google.com",
        "adsrvr.org", "doubleclick.net", "googleadservices.com", "googlesyndication.com",
        "app-measurement.com", "browser-intake-datadoghq.com", "google-analytics.com",
        "hotjar.io", "metrics.icloud.com", "segment.io",
    )

    @Test fun canonicalOrderNeverChangesAndMasksAreOnlyFourteenBits() {
        assertEquals(canonical, ConnectionAdBlock.families)
        assertEquals(canonical.take(8), ConnectionAdBlock.adFamilies)
        assertEquals(canonical.drop(8), ConnectionAdBlock.trackerFamilies)
        assertThrows(IllegalArgumentException::class.java) { Families(16384) }
        assertThrows(IllegalArgumentException::class.java) { Families(-1) }
        assertThrows(IllegalArgumentException::class.java) { Families.Empty.toggled(14) }
        canonical.indices.forEach {
            assertEquals(listOf(it), Families.Empty.toggled(it).indices())
            assertEquals(Families.Empty, Families.Empty.toggled(it).toggled(it))
        }
    }

    @Test fun exactLocalGeneratedJsonOnlySubtractsFixedDomainMatchesAndDnsHosts() {
        data class Row(val mask: Int, val omit: List<String>, val expected: Int, val ads: Boolean = true,
                       val trackers: Boolean = true, val udp: Boolean = true)
        val cases = listOf(
            Row(0, emptyList(), 14), Row(32, listOf("doubleclick.net"), 13),
            Row(1024, listOf("google-analytics.com"), 13, udp = false),
            Row(32, emptyList(), 6, ads = false), Row(255, canonical.take(8), 6, udp = false),
            Row(16128, canonical.drop(8), 8), Row(16383, canonical, 0), Row(16383, canonical, 0, udp = false),
        )
        for (mode in listOf(Modules.Mode.Vpn, Modules.Mode.ProxyOnly)) for (row in cases) {
            val existing = RulesBean(domain = listOf("domain:existing-filter.test"), outboundTag = AppConfig.TAG_BLOCKED)
            val ordinary = RulesBean(network = "tcp,udp", outboundTag = "ordinary")
            val config = config(existing, ordinary)
            val values = Modules.Values(row.ads, row.trackers, row.udp)
            val evidence = AndroidModuleRuntimePolicy.applyToGeneratedXray(
                config, Modules.Snapshot(0, values), vpn.copy(mode = mode), Families(row.mask),
            )
            assertEquals(values, evidence.requestedModuleValues)
            val lifecycle = AndroidModuleLifecycle514 { 0L }
            lifecycle.begin("owned-test-generation")
            lifecycle.configure("owned-test-generation", evidence, null)
            assertFalse(lifecycle.ready("owned-test-generation"))
            val receipt = lifecycle.snapshot()
            assertEquals(receipt, AndroidModuleStatus514.decode(AndroidModuleStatus514.encode(receipt)))
            val json = Gson().toJsonTree(config).asJsonObject
            val rules = json.getAsJsonObject("routing").getAsJsonArray("rules")
            val dnsHosts = json.getAsJsonObject("dns").getAsJsonObject("hosts")
            val expected = ((if (row.ads) canonical.take(8) else emptyList()) +
                (if (row.trackers) canonical.drop(8) else emptyList())).filterNot(row.omit::contains)
            for ((id, category, wanted) in listOf(
                Triple("ad_block", canonical.take(8), row.ads), Triple("anti_tracking", canonical.drop(8), row.trackers),
            )) {
                val state = receipt.states.single { it.moduleId == id }
                val applied = expected.any(category::contains)
                assertEquals(wanted, state.desired)
                assertEquals(applied, state.effective)
                assertEquals(when {
                    applied -> AndroidModuleLifecycle514.Reason.Activated
                    wanted -> AndroidModuleLifecycle514.Reason.DomainRuleNotIncluded
                    else -> AndroidModuleLifecycle514.Reason.NotRequested
                }, state.reason)
            }
            assertEquals(row.expected, expected.size)
            assertEquals(expected.map { "domain:$it" }.toSet() + "domain:existing-filter.test", dnsHosts.keySet())
            expected.forEach { assertEquals(listOf("0.0.0.0", "::"), dnsHosts.getAsJsonArray("domain:$it").map { v -> v.asString }) }
            assertEquals("192.0.2.1", dnsHosts.get("domain:existing-filter.test").asString)
            assertEquals(if (row.udp) 1 else 0, rules.count { it.asJsonObject.get("port")?.asString == "443" })
            assertEquals(if (expected.isEmpty()) 2 + (if (row.udp) 1 else 0) else 3 + (if (row.udp) 1 else 0), rules.size())
            assertEquals(ordinary, config.routing.rules.last())
            assertEquals(existing, config.routing.rules[config.routing.rules.lastIndex - 1])
            val generated = config.routing.rules.dropLast(2).firstOrNull { it.domain != null }
            assertEquals(expected.takeIf { it.isNotEmpty() }?.map { "domain:$it" }, generated?.domain)
            assertTrue(config.routing.rules.none { it.domain?.isEmpty() == true })
        }
    }

    @Test fun disabledBlocksComplexOwnershipAndMissingModeNeverReadExceptions() {
        var reads = 0
        fun resolve(mode: Modules.Mode? = Modules.Mode.Vpn, scope: Modules.Scope = vpn,
                    ordinary: Boolean = true, values: Modules.Values = filters) =
            ModuleDomainExceptions514.forGeneratedRoute(mode, scope, ordinary, values) {
                reads++
                Revision("unused", Families(32))
            }
        assertEquals(Families.Empty, resolve(mode = null))
        assertEquals(Families.Empty, resolve(mode = Modules.Mode.ProxyOnly))
        assertEquals(Families.Empty, resolve(ordinary = false)) // Chain, group, foreign core, or export.
        assertEquals(Families.Empty, resolve(scope = vpn.copy(blockRouteAvailable = false)))
        assertEquals(Families.Empty, resolve(Modules.Mode.Root, vpn.copy(mode = Modules.Mode.Root)))
        assertEquals(Families.Empty, resolve(values = Modules.Values(udp443 = true)))
        for (path in Modules.PathKind.entries.filter { it != Modules.PathKind.GeneratedXray }) {
            assertEquals(Families.Empty, resolve(scope = vpn.copy(path = path)))
        }
        assertEquals(0, reads)
        assertEquals(Families(32), resolve())
        assertEquals(1, reads)
    }

    @Test fun rootAndFoxKeepTheirOwnOriginalFilteringIncludingMandatoryUdp() {
        val root = vpn.copy(mode = Modules.Mode.Root)
        val prefs = Modules.Snapshot(0, filters)
        val expected = AndroidModuleRuntimePolicy.generatedXray(root, prefs)
        assertNotNull(expected)
        assertEquals(expected, AndroidModuleRuntimePolicy.generatedXray(root, prefs, Families(16383)))
        val fox = vpn.copy(path = Modules.PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true)
        val json = JsonParser.parseString("""{"outbounds":[{"tag":"block","protocol":"blackhole"}],"dns":{"hosts":{}},"routing":{"rules":[{"type":"field","network":"udp","port":"443","outboundTag":"block"}]}}""").asJsonObject
        val untouched = json.deepCopy()
        val built = AndroidModuleRuntimePolicy.managedFoxCopy(fox, Modules.Snapshot(0, filters.copy(udp443 = true)), json, "block")!!.config
        assertEquals(14, built.getAsJsonObject("dns").getAsJsonObject("hosts").size())
        assertEquals(1, built.getAsJsonObject("routing").getAsJsonArray("rules").count { it.asJsonObject.get("port")?.asString == "443" })
        assertEquals(untouched, json)
    }

    @Test fun atomicStoreUsesCompareReplaceAndExplicitClearWithoutAba() {
        val store = ModuleDomainExceptions514.Store(directory.toFile())
        assertEquals(Revision.Empty, store.read())
        assertNull(store.replace(Revision.Empty, Families(32)) { false })
        assertEquals(Revision.Empty, store.read())
        assertEquals(0L, Files.list(directory).use { it.count() })
        val saved = store.replace(Revision.Empty, Families(32)) { true }!!
        val rawPath = directory.resolve("connection-module-domain-exceptions-v1")
        val raw = Files.readString(rawPath)
        assertFalse("doubleclick.net" in raw)
        assertEquals(saved, ModuleDomainExceptions514.decode(raw))
        assertEquals(saved, ModuleDomainExceptions514.Store(directory.toFile()).read())
        assertNull(store.replace(Revision.Empty, Families(1024)) { error("must not reach commit") })
        val cleared = store.replace(saved, Families.Empty) { true }!!
        assertNotEquals(Revision.Empty, cleared)
        assertEquals(Families.Empty, cleared.families)
        assertNull(store.replace(saved, Families(32)) { true })
        assertEquals(cleared, store.read())
        assertEquals(1L, Files.list(directory).use { it.count() })
    }

    @Test fun corruptOrOverlongDataCannotBeCommittedOrLoosenLegacyPolicy() {
        val store = ModuleDomainExceptions514.Store(directory.toFile())
        val rawPath = directory.resolve("connection-module-domain-exceptions-v1")
        listOf("invalid", "x".repeat(200), "1:12345678-0000-0000-0000-000000000000:16384\n",
            "1:12345678-0000-0000-0000-000000000000:0032\n",
        ).forEach {
            Files.writeString(rawPath, it)
            assertNull(store.read())
            assertNull(store.replace(Revision.Empty, Families(32)) { error("must not reach commit") })
            assertEquals(Families.Empty, ModuleDomainExceptions514.forGeneratedRoute(vpn.mode, vpn, true, filters, store::read))
            assertEquals(it, Files.readString(rawPath))
        }
    }

    private fun config(vararg rules: RulesBean) = V2rayConfig(
        log = V2rayConfig.LogBean(), inbounds = arrayListOf(),
        outbounds = arrayListOf(V2rayConfig.OutboundBean(tag = AppConfig.TAG_BLOCKED, protocol = "blackhole"),
            V2rayConfig.OutboundBean(tag = "ordinary", protocol = "freedom")),
        dns = V2rayConfig.DnsBean(hosts = mapOf("domain:existing-filter.test" to "192.0.2.1")),
        routing = V2rayConfig.RoutingBean("AsIs", rules = arrayListOf(*rules)),
    )
}
