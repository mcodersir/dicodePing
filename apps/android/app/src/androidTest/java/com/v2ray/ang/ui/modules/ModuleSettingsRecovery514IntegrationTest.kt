package com.v2ray.ang.ui.modules

import androidx.compose.ui.test.assertDoesNotExist
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.core.ModuleSettingsCheckpoint514
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import java.io.File

class ModuleSettingsRecovery514IntegrationTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun saveReviewAndRestoreChangesOnlyModuleSwitchesWithoutRestart() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val file = File(context.noBackupFilesDir, "connection-module-checkpoint-v1")
        val previousCheckpoint = file.takeIf(File::isFile)?.readBytes()
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val oldMode = MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)
        val oldRoot = if (settings.containsKey(AppConfig.PREF_ROOT_MODE_ENABLE)) settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE) else null
        val oldSelected = MmkvManager.getSelectServer()
        val guid = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
            remarks = "Local checkpoint fixture", server = "127.0.0.1", serverPort = "39001"))
        try {
            file.delete()
            MmkvManager.setSelectServer(guid)
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_MODE, AppConfig.VPN))
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false))
            val starting = requireNotNull(MmkvManager.readModulePreferences(300))
            val original = requireNotNull(MmkvManager.updateModulePreferences(
                Module.entries.associateWith { it == Module.Ads }, starting))
            val request = LauncherManager.connectionRequestVersion()
            val profile = requireNotNull(MmkvManager.decodeServerConfig(guid))
            ActivityScenario.launch(ModulesActivity::class.java).use {
                val save = compose.onNodeWithTag("module-checkpoint-save")
                compose.waitUntil(5_000) {
                    runCatching { save.fetchSemanticsNode(); true }.getOrDefault(false)
                }
                save.performScrollTo()
                compose.waitUntil(5_000) {
                    runCatching { save.assertIsEnabled(); true }.getOrDefault(false)
                }
                save.performClick()
                compose.waitUntil(5_000) { MmkvManager.readModuleCheckpoint() is ModuleSettingsCheckpoint514.Read.Found }
                assertEquals(original.values, (MmkvManager.readModuleCheckpoint() as ModuleSettingsCheckpoint514.Read.Found).saved.values)
            }
            val changed = requireNotNull(MmkvManager.updateModulePreferences(mapOf(Module.Ads to false), original))
            ActivityScenario.launch(ModulesActivity::class.java).use {
                val review = compose.onNodeWithTag("module-checkpoint-review")
                compose.waitUntil(5_000) { compose.onAllNodesWithTag("module-checkpoint-review").fetchSemanticsNodes().isNotEmpty() }
                review.performScrollTo()
                compose.waitUntil(5_000) { runCatching { review.assertIsEnabled(); true }.getOrDefault(false) }
                review.performClick()
                compose.waitUntil(5_000) { compose.onAllNodesWithTag("module-checkpoint-confirm").fetchSemanticsNodes().isNotEmpty() }
                assertEquals(changed, MmkvManager.readModulePreferences(300))
                compose.onNodeWithTag("module-checkpoint-confirm").performClick()
                compose.waitUntil(5_000) { MmkvManager.readModulePreferences(300)?.values == original.values }
                compose.onNodeWithTag("module-checkpoint-confirm").assertDoesNotExist()
                val restored = requireNotNull(MmkvManager.readModulePreferences(300))
                assertEquals(changed.revision + 1, restored.revision)
                assertEquals(changed.archiveEpoch, restored.archiveEpoch)
                assertEquals(guid, MmkvManager.getSelectServer())
                assertEquals(request, LauncherManager.connectionRequestVersion())
                assertEquals(profile, MmkvManager.decodeServerConfig(guid))
            }
        } finally {
            if (previousCheckpoint == null) file.delete() else file.writeBytes(previousCheckpoint)
            if (oldRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, oldRecord)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, oldMode)
            if (oldRoot == null) settings.removeValueForKey(AppConfig.PREF_ROOT_MODE_ENABLE)
            else MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, oldRoot)
            MmkvManager.tryRemoveServer(guid)
            oldSelected?.let(MmkvManager::setSelectServer)
        }
    }
}
