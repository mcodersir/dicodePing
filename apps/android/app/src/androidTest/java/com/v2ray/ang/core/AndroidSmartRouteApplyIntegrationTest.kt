package com.v2ray.ang.core

import androidx.test.platform.app.InstrumentationRegistry
import com.google.gson.JsonParser
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import org.junit.Assert.*
import org.junit.Test

class AndroidSmartRouteApplyIntegrationTest {
    @Test fun acceptedPresetChangesNextGeneratedConfigNotExportReloadOrUnrelatedProfile() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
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
        var saved: AndroidSmartRoutePolicy.Saved? = null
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
            saved = requireNotNull(AndroidSmartRuntime514.apply(context, review) {})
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
            assertTrue(AndroidSmartRuntime514.undo(requireNotNull(saved)) {})
            saved = null
            assertNull(CoreConfigManager.getV2rayConfig(context, guid, prepared, smartMode = Mode.Vpn,
                smartSession = session).smartRuntime)
        } finally {
            saved?.let { AndroidSmartRuntime514.undo(it) {} }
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
