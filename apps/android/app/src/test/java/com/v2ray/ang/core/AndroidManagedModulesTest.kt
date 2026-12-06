package com.v2ray.ang.core

import com.google.gson.JsonParser
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.nio.file.Files
import java.util.concurrent.CancellationException
import com.v2ray.ang.core.AndroidManagedModules as Modules

class AndroidManagedModulesTest {
    private val vpn = Modules.Scope(1, Modules.Mode.Vpn, Modules.PathKind.GeneratedXray, true, true)
    private val ads = Modules.Change(Modules.Module.Ads, true)
    private val trackers = Modules.Change(Modules.Module.Trackers, true)
    private val check = Modules.Change(Modules.Module.PostConnectCheck, true)

    @Test fun revisionAndCompatibilityAreAtomicAndLegacyKeysRemainReadOnly() = temp { dir ->
        var legacy = Modules.Values(trackers = true)
        val store = LocalAndroidModulePolicyStore(dir) { legacy }
        val peer = Modules(LocalAndroidModulePolicyStore(dir) { legacy })
        val manager = Modules(store)
        val before = manager.snapshot()
        assertEquals(Modules.Snapshot(0, legacy), before)
        val update = manager.prepare(before, vpn, listOf(ads, check))
        assertEquals(listOf(Modules.Outcome.NextConnection, Modules.Outcome.NextReadyEvent), update.decisions.map { it.outcome })
        assertEquals(Modules.Result.Conflict, manager.commit(update, { vpn.copy(generation = 2) }))
        legacy = Modules.Values()
        assertEquals(Modules.Result.Conflict, manager.commit(update, { vpn }))
        legacy = before.values
        val committed = manager.commit(update, { vpn }) as Modules.Result.Saved
        assertEquals(Modules.Snapshot(1, Modules.Values(ads = true, trackers = true, postConnectCheck = true)), committed.snapshot)
        assertEquals(committed.snapshot, peer.snapshot())
        assertEquals(Modules.Values(trackers = true), legacy)
        assertEquals(Modules.Result.Conflict, peer.commit(update, { vpn }))
    }

    @Test fun customJsonIsReadOnlyAndIndependentDiagnosticMayBeExplicitlySelected() = temp { dir ->
        val manager = Modules(LocalAndroidModulePolicyStore(dir) { Modules.Values() })
        val scope = vpn.copy(path = Modules.PathKind.ImportedJson)
        val draft = manager.prepare(manager.snapshot(), scope, listOf(ads, check))
        assertEquals(Modules.Outcome.ReadOnlyConfiguration, draft.decisions.first().outcome)
        assertEquals(Modules.Result.ReviewRequired, manager.commit(draft, { scope }))
        assertFalse(Files.exists(dir.resolve("managed-modules-v1")))
        val saved = manager.commit(draft, { scope }, acceptCompatibleSubset = true) as Modules.Result.Saved
        val custom = JsonParser.parseString("""{"outbounds":[{"tag":"blocked","protocol":"blackhole"}],"routing":{"rules":[]}}""").asJsonObject
        val before = custom.deepCopy()
        assertNull(Modules.managedFoxBridgeCopy(scope, saved.snapshot, custom, "blocked"))
        assertNull(Modules.generatedRoutingPlan(scope, saved.snapshot))
        assertEquals(before, custom)
        assertFalse(saved.snapshot.values.ads)
        assertTrue(saved.snapshot.values.postConnectCheck)
    }

    @Test fun cancelledCommitAndStaleGenerationBoundariesDoNotPersist() = temp { dir ->
        val manager = Modules(LocalAndroidModulePolicyStore(dir) { Modules.Values() })
        val draft = manager.prepare(manager.snapshot(), vpn, listOf(trackers))
        var checkpoints = 0
        try {
            manager.commit(draft, { vpn }, checkpoint = {
                if (++checkpoints == 4) throw CancellationException("fixture stopped")
            })
            throw AssertionError("cancelled transaction persisted")
        } catch (_: CancellationException) {}
        assertEquals(4, checkpoints)
        assertEquals(draft.base, manager.snapshot())
        assertFalse(Files.exists(dir.resolve("managed-modules-v1")))
        Files.list(dir).use { assertFalse(it.anyMatch { p -> p.fileName.toString().startsWith(".managed-modules-") }) }
        var actualScopeReads = 0
        val result = manager.commit(draft, { if (++actualScopeReads >= 4) vpn.copy(generation = 2) else vpn })
        assertEquals(Modules.Result.Conflict, result)
        assertEquals(draft.base, manager.snapshot())
    }

    @Test fun managedTransformsReuseExistingRulesAndRequireBlockRoute() {
        val prefs = Modules.Snapshot(3, Modules.Values(ads = true, trackers = true, udp443 = true))
        val builtIn = Modules.generatedRoutingPlan(vpn, prefs)
        assertNotNull(builtIn)
        assertTrue(builtIn!!.blockUdp443)
        assertTrue("domain:doubleclick.net" in builtIn.domainRules)
        assertFalse(builtIn.domainRules.any { it.contains("youtube", ignoreCase = true) })
        assertNull(Modules.generatedRoutingPlan(vpn.copy(blockRouteAvailable = false), prefs))
        assertEquals(Modules.Outcome.UnsupportedMode,
            Modules.capability(vpn.copy(mode = Modules.Mode.Root), Modules.Module.Udp443))
        val owned = JsonParser.parseString("""{"outbounds":[{"tag":"blocked","protocol":"blackhole"}],"routing":{"rules":[]},"dns":{}}""").asJsonObject
        val before = owned.deepCopy()
        val fox = vpn.copy(path = Modules.PathKind.ManagedFoxBridge)
        val result = Modules.managedFoxBridgeCopy(fox, prefs, owned, "blocked")
        assertNotNull(result)
        assertEquals(2, result!!.config.getAsJsonObject("routing").getAsJsonArray("rules").size())
        assertEquals(before, owned)
        assertNull(Modules.managedFoxBridgeCopy(fox, prefs, owned, "unknown"))
    }

    @Test fun corruptStoredRecordIsNotSilentlyReplacedByOldPreferences() = temp { dir ->
        Files.write(dir.resolve("managed-modules-v1"), "DM1:1:0000\ntrailing".toByteArray())
        val manager = Modules(LocalAndroidModulePolicyStore(dir) { Modules.Values(ads = true) })
        try {
            manager.snapshot()
            throw AssertionError("corrupt committed transaction silently ignored")
        } catch (_: java.io.IOException) {}
    }

    private fun temp(block: (java.nio.file.Path) -> Unit) {
        val dir = Files.createTempDirectory("dicode-modules-test")
        try { block(dir) }
        finally { dir.toFile().deleteRecursively() }
    }
}
