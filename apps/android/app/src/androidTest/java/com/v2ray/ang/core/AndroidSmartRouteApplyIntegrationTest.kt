package com.v2ray.ang.core

import androidx.test.platform.app.InstrumentationRegistry
import com.google.gson.JsonParser
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.tencent.mmkv.MMKV
import com.v2ray.ang.handler.MmkvManager
import org.junit.Assert.*
import org.junit.Test

class AndroidSmartRouteApplyIntegrationTest {
    @Test fun acceptedPresetChangesNextGeneratedConfigNotExportReloadOrUnrelatedProfile() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldRequest = settings.decodeString("dicode_connection_cancellation")
        val originalSmart = requireNotNull(MmkvManager.withSmartRoutePreferences { _, store -> store.read() })
        val oldSelected = MmkvManager.getSelectServer()
        val previousMode = MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)
        val previousRoot = MmkvManager.decodeSettingsBool(AppConfig.PREF_ROOT_MODE_ENABLE)
        val previousBase = requireNotNull(MmkvManager.readModulePreferences(300))
        val profile = ProfileItem(configType = EConfigType.SOCKS, remarks = "Local Smart fixture",
            server = "127.0.0.1", serverPort = "39001")
        val guid = MmkvManager.encodeServerConfig("", profile)
        val raw = """{"inbounds":[{"port":38008,"protocol":"socks","tag":"socks","listen":"127.0.0.1","settings":{"auth":"noauth"}}],"outbounds":[{"tag":"proxy","protocol":"freedom"}],"routing":{"rules":[]}}"""
        val importedGuid = MmkvManager.encodeServerConfigWithRaw(
            "", ProfileItem(configType = EConfigType.CUSTOM, remarks = "Local imported fixture"), raw,
        )
        try {
            MmkvManager.setSelectServer(guid)
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_MODE, AppConfig.VPN))
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false))
            val baseline = requireNotNull(MmkvManager.updateModulePreferences(
                Module.entries.associateWith { it == Module.Udp443 }, previousBase))
            // The baseline may already normalize runtime inbounds/stats; Smart must not change
            // that baseline, and must never write the original imported profile.
            val importedBaseline = CoreConfigManager.getV2rayConfig(context, importedGuid)
            assertTrue(importedBaseline.status)
            val state = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
            val review = state.review(Profile.Security)
            assertTrue(review.binding.base.values.udp443)
            assertFalse(review.binding.base.values.ads)
            val saved = requireNotNull(AndroidSmartRuntime514.apply(context, review) {})
            assertEquals(baseline, MmkvManager.readModulePreferences(300))
            val prepared = CoreConfigManager.prepareRuntimeLaunch(context, guid, requireNotNull(MmkvManager.decodeServerConfig(guid)))
            val session = LauncherManager.connectionRequestVersion()
            val active = CoreConfigManager.getV2rayConfig(context, guid, prepared,
                smartMode = Mode.Vpn, smartSession = session)
            assertTrue(active.status)
            assertTrue(active.smartRuntime?.values?.ads == true)
            assertTrue(active.smartRuntime?.values?.trackers == true)
            assertTrue(active.smartRuntime?.values?.udp443 == true)
            val filter = requireNotNull(ConnectionAdBlock.plan(true, ConnectionAdBlock.ProfilePath.BuiltInXray, true, true))
            val rules = JsonParser.parseString(active.content).asJsonObject.getAsJsonObject("routing").getAsJsonArray("rules")
            assertTrue(rules.any { rule ->
                val row = rule.asJsonObject
                row.get("outboundTag")?.asString == AppConfig.TAG_BLOCKED &&
                    row.getAsJsonArray("domain")?.map { it.asString } == filter.domainRules
            })
            assertNull(CoreConfigManager.getV2rayConfig(context, guid).smartRuntime)
            assertNull(CoreConfigManager.getV2rayConfig(context, guid, prepared, smartMode = Mode.Root,
                smartSession = session).smartRuntime)
            assertNull(CoreConfigManager.getV2rayConfig(context, guid, prepared, smartMode = Mode.Vpn,
                smartSession = session, reuseSmart = true).smartRuntime)
            MmkvManager.setSelectServer(importedGuid)
            val imported = CoreConfigManager.getV2rayConfig(context, importedGuid, null,
                smartMode = Mode.Vpn, smartSession = session)
            assertTrue(imported.status)
            assertNull(imported.smartRuntime)
            assertEquals(JsonParser.parseString(importedBaseline.content), JsonParser.parseString(imported.content))
            assertEquals(raw, MmkvManager.decodeServerRaw(importedGuid))
            assertEquals(AndroidSmartRuntime514.State.Unavailable(AndroidSmartRuntime514.Reason.Imported),
                AndroidSmartRuntime514.read(context))
            MmkvManager.setSelectServer(guid)
            assertNotNull(CoreConfigManager.getV2rayConfig(context, guid, prepared, smartMode = Mode.Vpn,
                smartSession = session, reuseSmart = true, previousSmart = active.smartRuntime).smartRuntime)
            assertTrue(AndroidSmartRuntime514.undo(saved) {})
            val defaultConfig = CoreConfigManager.getV2rayConfig(context, guid, prepared, smartMode = Mode.Vpn,
                smartSession = session)
            assertTrue(defaultConfig.status)
            assertNull(defaultConfig.smartRuntime)

            val beforeNewRequest = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
            val second = requireNotNull(AndroidSmartRuntime514.apply(context, beforeNewRequest.review(Profile.Security)) {})
            val oldRemoval = requireNotNull((AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready).reviewRemoval())
            val nextSession = LauncherManager.beginConnectionRequest()
            assertNotEquals(session, nextSession)
            assertFalse(AndroidSmartRuntime514.undo(second) {})
            assertFalse(AndroidSmartRuntime514.remove(context, oldRemoval) {})
            val activeNext = CoreConfigManager.getV2rayConfig(context, guid, prepared,
                smartMode = Mode.Vpn, smartSession = nextSession)
            assertTrue(activeNext.smartRuntime?.values?.ads == true)

            val reopened = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
            val stale = requireNotNull(reopened.reviewRemoval())
            // Even writing the same choice at a newer store revision invalidates old confirmation.
            requireNotNull(MmkvManager.withSmartRoutePreferences { _, store ->
                store.replace(reopened.version, reopened.version.choice) { true }
            })
            assertFalse(AndroidSmartRuntime514.remove(context, stale) {})
            val current = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
            val removal = requireNotNull(current.reviewRemoval())
            MmkvManager.setSelectServer(importedGuid)
            assertFalse(AndroidSmartRuntime514.remove(context, removal) {})
            assertEquals(raw, MmkvManager.decodeServerRaw(importedGuid))
            MmkvManager.setSelectServer(guid)
            val matching = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
            assertTrue(AndroidSmartRuntime514.remove(context, requireNotNull(matching.reviewRemoval())) {})
            assertEquals(nextSession, LauncherManager.connectionRequestVersion())
            assertEquals(baseline, MmkvManager.readModulePreferences(300))
            val sameRunningConfig = CoreConfigManager.getV2rayConfig(context, guid, prepared,
                smartMode = Mode.Vpn, smartSession = nextSession, reuseSmart = true, previousSmart = activeNext.smartRuntime)
            assertTrue(sameRunningConfig.smartRuntime?.values?.ads == true)
            val restoredConfig = CoreConfigManager.getV2rayConfig(context, guid, prepared,
                smartMode = Mode.Vpn, smartSession = nextSession)
            assertTrue(restoredConfig.status)
            assertNull(restoredConfig.smartRuntime)
            assertEquals(JsonParser.parseString(defaultConfig.content), JsonParser.parseString(restoredConfig.content))
        } finally {
            if (oldRequest == null) settings.removeValueForKey("dicode_connection_cancellation")
            else settings.encode("dicode_connection_cancellation", oldRequest)
            MmkvManager.withSmartRoutePreferences { _, store ->
                val latest = store.read()
                if (latest != null && latest.choice != originalSmart.choice) {
                    store.replace(latest, originalSmart.choice) { true }
                }
            }
            val current = MmkvManager.readModulePreferences(300)
            if (current != null) MmkvManager.updateModulePreferences(Module.entries.associateWith(previousBase.values::get), current)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, previousMode)
            MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, previousRoot)
            MmkvManager.tryRemoveServer(guid)
            MmkvManager.tryRemoveServer(importedGuid)
            oldSelected?.let(MmkvManager::setSelectServer)
        }
    }
}
