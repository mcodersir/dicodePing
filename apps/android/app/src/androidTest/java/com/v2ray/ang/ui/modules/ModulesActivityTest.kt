package com.v2ray.ang.ui.modules

import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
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
    @Test fun importedJsonExplanationStaysWithTheFilteredSwitches() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val previousSelected = MmkvManager.getSelectServer()
        val seeded = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Ads to true)))
        val raw = """{"outbounds":[{"protocol":"freedom","tag":"untouched"}]}"""
        val guid = MmkvManager.encodeServerConfigWithRaw(
            "", ProfileItem(configType = EConfigType.CUSTOM, remarks = "Local UI fixture"), raw,
        )
        try {
            assertTrue(settings.encode(ModulePreferenceRecord.KEY, seeded.encode()))
            MmkvManager.setSelectServer(guid)
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                var explanation = ""
                var liveDisclaimer = ""
                scenario.onActivity { activity ->
                    explanation = activity.getString(R.string.module_manager_raw_readonly)
                    liveDisclaimer = activity.getString(R.string.module_manager_live_unknown)
                }
                val search = compose.onNodeWithTag("modules-search")
                search.performTextInput("۴۴۳")
                val note = compose.onNodeWithTag("modules-filter-compatibility")
                compose.waitUntil(5_000) {
                    runCatching { note.assertTextEquals(explanation); true }.getOrDefault(false)
                }
                note.assert(hasAnyAncestor(hasTestTag("modules-traffic-filters")))
                val udp = compose.onNodeWithTag("modules-switch-Udp443")
                udp.performScrollTo().assertIsOff().performClick()
                compose.waitUntil(5_000) { runCatching { udp.assertIsOn(); true }.getOrDefault(false) }
                assertEquals(raw, MmkvManager.decodeServerRaw(guid))
                assertTrue(MmkvManager.readModulePreferences(300)?.values?.udp443 == true)

                search.performScrollTo().performTextReplacement("diagnostics")
                compose.onNodeWithTag("modules-switch-PostConnectCheck").assertExists()
                note.assertDoesNotExist()
                compose.onNodeWithText(liveDisclaimer).assertExists()
            }
        } finally {
            try {
                assertTrue(MmkvManager.tryRemoveServer(guid))
            } finally {
                previousSelected?.let(MmkvManager::setSelectServer)
                if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
                else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
            }
        }
    }

    @Test fun smartPresetsPreviewSavedAndSuggestedValuesWithoutApplying() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val seeded = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Udp443 to true)))
        try {
            assertTrue(settings.encode(ModulePreferenceRecord.KEY, seeded.encode()))
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("modules-switch-Udp443").fetchSemanticsNodes().isNotEmpty()
                }
                var adsOn = ""
                var adsUnchanged = ""
                var udpUnchanged = ""
                scenario.onActivity { activity ->
                    val savedOn = activity.getString(R.string.module_manager_saved_on)
                    val savedOff = activity.getString(R.string.module_manager_saved_off)
                    val keep = activity.getString(R.string.smart_preview_target_unchanged)
                    adsOn = activity.getString(R.string.smart_preview_comparison,
                        savedOff, activity.getString(R.string.smart_preview_target_on))
                    adsUnchanged = activity.getString(R.string.smart_preview_comparison, savedOff, keep)
                    udpUnchanged = activity.getString(R.string.smart_preview_comparison, savedOn, keep)
                }
                val custom = compose.onNodeWithTag("smart-profile-Custom")
                custom.performScrollTo().assertIsSelected()
                for (preset in listOf("Performance", "Balanced", "Security", "Stability", "Custom", "Security")) {
                    compose.onNodeWithTag("smart-profile-$preset").performScrollTo()
                        .assert(SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.RadioButton))
                        .performClick().assertIsSelected()
                    compose.onNodeWithTag("smart-comparison-Ads").performScrollTo()
                        .assertTextEquals(if (preset == "Balanced" || preset == "Security") adsOn else adsUnchanged)
                    compose.onNodeWithTag("smart-comparison-Udp443").performScrollTo().assertTextEquals(udpUnchanged)
                    assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
                }
                scenario.recreate()
                compose.onNodeWithTag("smart-profile-Security").performScrollTo().assertIsSelected()
                assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
            }
        } finally {
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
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
