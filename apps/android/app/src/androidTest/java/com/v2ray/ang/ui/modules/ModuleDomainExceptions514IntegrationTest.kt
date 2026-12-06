package com.v2ray.ang.ui.modules

import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertIsOff
import androidx.compose.ui.test.assertIsOn
import androidx.compose.ui.test.assertTextEquals
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.core.ModuleDomainExceptions514
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test
import java.io.File

/** Owned emulator only. The profile is edited as settings; no tunnel or socket is started. */
class ModuleDomainExceptions514IntegrationTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun reviewSaveRejectStaleAndClearWithoutReconnect() {
        val ctx = InstrumentationRegistry.getInstrumentation().targetContext
        val file = File(ctx.noBackupFilesDir, "connection-module-domain-exceptions-v1")
        val previousBytes = file.takeIf(File::isFile)?.readBytes()
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldMode = MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)
        val oldRoot = if (settings.containsKey(AppConfig.PREF_ROOT_MODE_ENABLE))
            settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE) else null
        val oldSelection = MmkvManager.getSelectServer()
        val root = AppConfig.PREF_ROOT_MODE_ENABLE
        val guid = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
            remarks = "Local exception fixture", server = "127.0.0.1", serverPort = "39003"))
        try {
            if (file.exists()) assertTrue(file.delete())
            MmkvManager.setSelectServer(guid)
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_MODE, AppConfig.VPN))
            assertTrue(MmkvManager.encodeSettings(root, false))
            val profile = requireNotNull(MmkvManager.decodeServerConfig(guid))
            val request = LauncherManager.connectionRequestVersion()
            val switches = requireNotNull(MmkvManager.readModulePreferences(300))
            val before = requireNotNull(MmkvManager.readModuleDomainExceptions())
            assertEquals(ModuleDomainExceptions514.Revision.Empty, before)

            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                val open = compose.onNodeWithTag("module-family-open")
                val option = compose.onNodeWithTag("module-family-option-5")
                val review = compose.onNodeWithTag("module-family-review")
                val save = compose.onNodeWithTag("module-family-save")
                val status = compose.onNodeWithTag("module-family-status")

                fun waitFor(predicate: () -> Unit) =
                    compose.waitUntil(7_500) { runCatching { predicate(); true }.getOrDefault(false) }

                fun openEditor() {
                    open.performScrollTo()
                    waitFor { open.assertIsEnabled() }
                    open.performClick()
                    waitFor { review.fetchSemanticsNode() }
                    option.performScrollTo()
                }

                fun confirmReview() {
                    waitFor { review.assertIsEnabled() }
                    review.performClick()
                    waitFor { save.assertIsEnabled() }
                }

                fun waitForStatus(resource: Int) {
                    var expected = ""
                    scenario.onActivity { expected = it.getString(resource) }
                    waitFor { status.assertTextEquals(expected) }
                }

                openEditor()
                option.assertIsOff()
                review.assertIsNotEnabled()
                option.performClick()
                option.assertIsOn()
                assertEquals(before, MmkvManager.readModuleDomainExceptions())
                confirmReview()
                compose.onNodeWithText("doubleclick.net").assertExists()
                assertEquals(before, MmkvManager.readModuleDomainExceptions())
                save.performClick()
                waitForStatus(R.string.module_family_saved)
                val saved = requireNotNull(MmkvManager.readModuleDomainExceptions())
                assertEquals(ModuleDomainExceptions514.Families(32), saved.families)
                assertNotEquals(before, saved)

                openEditor()
                option.assertIsOn()
                compose.onNodeWithTag("module-family-clear").performScrollTo().performClick()
                confirmReview()
                assertTrue(MmkvManager.encodeSettings(root, true))
                save.performClick()
                waitForStatus(R.string.module_family_retry)
                assertEquals(saved, MmkvManager.readModuleDomainExceptions())
                assertTrue(MmkvManager.encodeSettings(root, false))

                openEditor()
                option.assertIsOn()
                compose.onNodeWithTag("module-family-clear").performScrollTo().performClick()
                confirmReview()
                save.performClick()
                waitForStatus(R.string.module_family_saved)
                val cleared = requireNotNull(MmkvManager.readModuleDomainExceptions())
                assertEquals(ModuleDomainExceptions514.Families.Empty, cleared.families)
                assertNotEquals(before, cleared)
                assertNotEquals(saved, cleared)
                assertEquals(switches, MmkvManager.readModulePreferences(300))
                assertEquals(guid, MmkvManager.getSelectServer())
                assertEquals(profile, MmkvManager.decodeServerConfig(guid))
                assertEquals(request, LauncherManager.connectionRequestVersion())
            }
        } finally {
            if (previousBytes == null) file.delete() else file.writeBytes(previousBytes)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, oldMode)
            if (oldRoot == null) settings.removeValueForKey(root) else settings.encode(root, oldRoot)
            MmkvManager.tryRemoveServer(guid)
            oldSelection?.let(MmkvManager::setSelectServer)
        }
    }
}
