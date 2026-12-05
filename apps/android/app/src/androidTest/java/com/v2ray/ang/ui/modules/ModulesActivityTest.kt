package com.v2ray.ang.ui.modules

import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.CoreConfigManager
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import org.junit.Assert.assertFalse
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

class ModulesActivityTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun accessibleSearchAndSwitchSaveTypedPreferenceWithoutMirroringLegacy() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val key = ConnectionAdBlock.UDP443_SETTING
        val prior = if (settings.containsKey(key)) settings.decodeBool(key) else null
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        try {
            settings.removeValueForKey(ModulePreferenceRecord.KEY)
            settings.encode(key, false)
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                compose.onNodeWithTag("modules-search").performTextInput("۴۴۳")
                val udp = compose.onNodeWithTag("modules-switch-Udp443")
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("modules-switch-Udp443").fetchSemanticsNodes().isNotEmpty()
                }
                udp.performScrollTo()
                    .assert(SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.Switch))
                    .assertIsOff().performClick()
                compose.waitUntil(5_000) { runCatching { udp.assertIsOn(); true }.getOrDefault(false) }
                compose.onNodeWithTag("modules-switch-Ads").assertDoesNotExist()
                assertFalse(settings.decodeBool(key))
                assertTrue(MmkvManager.readModulePreferences(300)?.values?.udp443 == true)
                assertEquals(1L, MmkvManager.readModulePreferences(300)?.revision)
                scenario.recreate()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("modules-switch-Udp443").fetchSemanticsNodes().isNotEmpty()
                }
                udp.performScrollTo()
                compose.waitUntil(5_000) { runCatching { udp.assertIsOn(); true }.getOrDefault(false) }
            }
        } finally {
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
            if (prior == null) settings.removeValueForKey(key) else settings.encode(key, prior)
        }
    }
    @Test fun undoRequiresTheExactCommittedRecordAndCurrentRestoreEpoch() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val saved = settings.decodeString(ModulePreferenceRecord.KEY)
        try {
            settings.removeValueForKey(ModulePreferenceRecord.KEY)
            val original = requireNotNull(MmkvManager.readModulePreferences(300))
            val module = com.v2ray.ang.core.AndroidManagedModules.Module.Udp443
            val change = !original.values.udp443
            val first = requireNotNull(MmkvManager.updateModulePreferences(mapOf(module to change), original))
            val undone = requireNotNull(MmkvManager.undoModulePreferences(original, first))
            assertEquals(original.values, undone.values)
            assertNull(MmkvManager.undoModulePreferences(original, first))

            val next = requireNotNull(MmkvManager.updateModulePreferences(mapOf(module to change), undone))
            val context = InstrumentationRegistry.getInstrumentation().targetContext
            val prepared = CoreConfigManager.prepareRuntimeLaunch(
                context, "local-module-fixture", ProfileItem(configType = EConfigType.VMESS),
            )
            assertTrue(prepared.modulePreferencesStillCurrent())
            assertEquals(next.values, prepared.modules?.values)
            // Simulate restoration of identical record bytes, without touching unrelated data.
            assertTrue(MmkvManager.withModulePreferencesRestoreLock {
                settings.encode(ModulePreferenceRecord.KEY, next.encode())
            } == true)
            assertFalse(prepared.modulePreferencesStillCurrent())
            assertNull(MmkvManager.undoModulePreferences(undone, next))
            assertEquals(next.values, MmkvManager.readModulePreferences(300)?.values)
            assertEquals(next.revision, MmkvManager.readModulePreferences(300)?.revision)
        } finally {
            if (saved == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, saved)
        }
    }

    @Test fun corruptRecordDoesNotUseLegacyValuesOrPermitOverwrite() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        try {
            settings.encode(ModulePreferenceRecord.KEY, "invalid-version")
            assertNull(MmkvManager.readModulePreferences(300))
            assertFalse(MmkvManager.encodeSettings(ConnectionAdBlock.UDP443_SETTING, true))
            assertEquals("invalid-version", settings.decodeString(ModulePreferenceRecord.KEY))
            val context = InstrumentationRegistry.getInstrumentation().targetContext
            val admission = runCatching {
                CoreConfigManager.prepareRuntimeLaunch(context, "local-module-fixture", ProfileItem(configType = EConfigType.VMESS))
            }
            assertTrue(admission.exceptionOrNull() is CoreConfigManager.ModulePreferencesUnavailable)
            val imported = CoreConfigManager.prepareRuntimeLaunch(context, "local-module-fixture", ProfileItem(configType = EConfigType.CUSTOM))
            assertNull(imported.modules)
            ActivityScenario.launch(ModulesActivity::class.java).use {
                compose.onNodeWithTag("modules-store-unavailable").assertExists()
                compose.onNodeWithTag("modules-switch-Udp443").assertDoesNotExist()
            }
        } finally {
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
        }
    }

}
