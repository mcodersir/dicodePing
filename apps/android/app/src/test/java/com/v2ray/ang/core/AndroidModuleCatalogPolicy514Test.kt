package com.v2ray.ang.core

import com.google.gson.JsonPrimitive
import com.google.gson.JsonParser
import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.PathKind
import com.v2ray.ang.core.AndroidManagedModules.Scope
import com.v2ray.ang.core.AndroidManagedModules.Values
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class AndroidModuleCatalogPolicy514Test {
    private val owned = Scope(1L, Mode.Vpn, PathKind.GeneratedXray,
        blockRouteAvailable = true, diagnosticPathAvailable = true)

    private fun catalog(vararg changes: Triple<String, String, String>): AndroidModuleCatalogPolicy514 {
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        for ((id, key, value) in changes) {
            root.getAsJsonArray("modules").first { it.asJsonObject.get("id").asString == id }
                .asJsonObject.getAsJsonArray(key).add(JsonPrimitive(value))
        }
        return AndroidModuleCatalogPolicy514.fromJson(root.toString())
    }

    @Test fun historyAdmitsOnlyTheQualifiedExplicitAndroidReceiptRow() {
        val root = com.google.gson.JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val row = root.getAsJsonArray("modules").first {
            it.asJsonObject.get("id").asString == "connection_quality_history"
        }.asJsonObject
        row.addProperty("activation", "explicit_action")
        row.addProperty("effect", "local_lab")
        row.add("support", com.google.gson.JsonParser.parseString(
            """[{"platform":["android"],"mode":["local_lab"],"ownership":null,"core":null,"capabilities":["android_active_optional_check_receipt"],"result":"code_backed"}]"""
        ))
        assertTrue(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsOptionalCheckHistory())
        row.addProperty("reconnect", "next_connection")
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsOptionalCheckHistory())
        row.addProperty("reconnect", "none")
        row.addProperty("activation", "preference")
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsOptionalCheckHistory())
    }

    @Test fun batterySaverStatusAdmitsOnlyTheQualifiedExplicitAndroidReceipt() {
        assertTrue(AndroidModuleCatalogPolicy514.current.supportsBatterySaverStatus())
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val row = root.getAsJsonArray("modules").first {
            it.asJsonObject.get("id").asString == "battery_saver"
        }.asJsonObject
        row.addProperty("reconnect", "next_connection")
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsBatterySaverStatus())
        row.addProperty("reconnect", "none")
        row.getAsJsonArray("support")[0].asJsonObject.add(
            "platform", JsonParser.parseString("[\"android\",\"windows\"]"))
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsBatterySaverStatus())
    }

    @Test fun smartAndLanAllowOnlyTheirExplicitLocalAndroidRows() {
        assertTrue(AndroidModuleCatalogPolicy514.current.supportsSmartReview())
        assertTrue(AndroidModuleCatalogPolicy514.current.supportsLanPreference())
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val rows = root.getAsJsonArray("modules")
        val smart = rows.first { it.asJsonObject.get("id").asString == "smart_engine" }.asJsonObject
        smart.addProperty("activation", "automatic")
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsSmartReview())
        val lan = rows.first { it.asJsonObject.get("id").asString == "local_network_access" }.asJsonObject
        lan.getAsJsonArray("support")[0].asJsonObject.add("core", JsonParser.parseString("[\"xray\"]"))
        assertFalse(AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsLanPreference())
    }

    @Test fun resolvesActualOwnershipAndIndependentDiagnostics() {
        val policy = AndroidModuleCatalogPolicy514.current
        assertEquals(Outcome.NextConnection, policy.capability(owned, Module.Ads))
        assertEquals(Outcome.BlockRouteUnavailable,
            policy.capability(owned.copy(blockRouteAvailable = false), Module.Ads))
        val imported = owned.copy(path = PathKind.ImportedJson)
        assertEquals(Outcome.ReadOnlyConfiguration, policy.capability(imported, Module.Ads))
        assertEquals(Outcome.NextReadyEvent, policy.capability(imported, Module.PostConnectCheck))
        assertEquals(Outcome.DiagnosticPathUnavailable,
            policy.capability(imported.copy(diagnosticPathAvailable = false), Module.PostConnectCheck))
        assertEquals(Outcome.UnsupportedMode,
            policy.capability(owned.copy(mode = Mode.Root), Module.PostConnectCheck))
        assertEquals(Outcome.AlreadyEnforced, policy.capability(
            owned.copy(path = PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true), Module.Udp443))
    }

    @Test fun refusesMissingDependencyWithoutAutoEnableAndAllowsCleanup() {
        val policy = catalog(Triple("ad_block", "dependencies", "anti_tracking"))
        val invalid = Values(ads = true, postConnectCheck = true)
        val valid = invalid.copy(trackers = true)
        assertFalse(policy.permitsChange(Values(), invalid))
        assertTrue(policy.permitsChange(Values(), valid))
        assertFalse(policy.permitsChange(valid, invalid))
        assertTrue(policy.permitsChange(invalid, Values()))
        assertEquals(Values(postConnectCheck = true), policy.eligibleValues(owned, invalid))
        assertEquals(valid, policy.eligibleValues(owned, valid))
    }

    @Test fun conflictsCannotBeCreatedAndNeitherWinsAtRuntime() {
        val policy = catalog(Triple("ad_block", "conflicts", "anti_tracking"),
            Triple("anti_tracking", "conflicts", "ad_block"))
        val invalid = Values(ads = true, trackers = true, udp443 = true)
        assertFalse(policy.permitsChange(Values(), invalid))
        assertEquals(Values(udp443 = true), policy.eligibleValues(owned, invalid))
    }

    @Test fun invalidCatalogRejectsDependencyCycles() {
        assertThrows(IllegalArgumentException::class.java) {
            catalog(Triple("ad_block", "dependencies", "anti_tracking"),
                Triple("anti_tracking", "dependencies", "ad_block"))
        }
    }

    @Test fun incompatibleStageCannotReachStoreEvenWithAcceptCompatibleSubset() {
        val starting = AndroidManagedModules.Snapshot(1, Values())
        var writes = 0
        val transaction = AndroidManagedModules(object : AndroidManagedModules.Store {
            override fun read(): AndroidManagedModules.Snapshot = starting
            override fun replace(expected: AndroidManagedModules.Snapshot, values: Values,
                                 beforeCommit: () -> Unit): AndroidManagedModules.Snapshot {
                ++writes
                return AndroidManagedModules.Snapshot(expected.revision + 1, values)
            }
        }, catalog(Triple("ad_block", "dependencies", "anti_tracking")))
        val draft = transaction.prepare(starting, owned, listOf(AndroidManagedModules.Change(Module.Ads, true)))
        assertEquals(Outcome.GraphConstraint, draft.decisions.single().outcome)
        assertEquals(starting.values, draft.desired)
        assertEquals(AndroidManagedModules.Result.ReviewRequired,
            transaction.commit(draft, { owned }, acceptCompatibleSubset = true))
        assertEquals(0, writes)
    }

    @Test fun filteredGraphCannotReportUnappliedPreferenceAsActive() {
        val policy = catalog(Triple("ad_block", "dependencies", "anti_tracking"))
        val requested = Values(ads = true, udp443 = true)
        val effective = policy.eligibleValues(owned, requested)
        val lifecycle = AndroidModuleLifecycle514 { 0L }
        lifecycle.begin("scope")
        lifecycle.configure("scope", AndroidModuleLifecycle514.Evidence(owned, effective, requested), null)
        assertFalse(lifecycle.ready("scope"))
        val status = lifecycle.states().associateBy { it.moduleId }
        val ads = requireNotNull(status["ad_block"])
        assertEquals(true, ads.desired)
        assertFalse(ads.effective)
        assertEquals(AndroidModuleLifecycle514.Phase.Unsupported, ads.phase)
        assertTrue(requireNotNull(status["udp_443_block"]).effective)
    }

    @Test fun runtimeAllowsAProvedMandatoryRuleToSatisfyDependencyWithoutAddingAnother() {
        val policy = catalog(Triple("ad_block", "dependencies", "udp_443_block"))
        val prefs = Values(ads = true)
        val bridge = owned.copy(path = PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true)
        assertFalse(policy.permitsChange(Values(), prefs)) // No route exception in global preferences.
        assertEquals(prefs, policy.eligibleValues(bridge, prefs))
        assertEquals(Values(), policy.eligibleValues(owned, prefs))
    }
}
