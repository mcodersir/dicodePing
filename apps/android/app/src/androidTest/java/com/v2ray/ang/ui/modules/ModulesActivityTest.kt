package com.v2ray.ang.ui.modules

import android.os.Build
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.runner.lifecycle.ActivityLifecycleMonitorRegistry
import androidx.test.runner.lifecycle.Stage
import com.tencent.mmkv.MMKV
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import com.v2ray.ang.core.AndroidSmartRoutePolicy
import com.v2ray.ang.core.AndroidSmartRuntime514
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.CoreConfigManager
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.ui.perappproxy.PerAppProxyActivity
import org.junit.Assert.assertFalse
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

class ModulesActivityTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun androidVpnLockdownSearchUsesCanonicalAndLocalizedNamesAndHidesForUnrelatedQuery() {
        val request = LauncherManager.connectionRequestVersion()
        ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
            var localizedTitle = ""
            var initialStatus = ""
            var emptyLabel = ""
            scenario.onActivity {
                localizedTitle = it.getString(R.string.module_lockdown_title)
                initialStatus = it.getString(if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q)
                    R.string.module_lockdown_api else R.string.module_lockdown_not_checked)
                emptyLabel = it.getString(R.string.module_manager_empty)
            }
            val search = compose.onNodeWithTag("modules-search")
            val status = compose.onNodeWithTag("module-lockdown-status")
            val settings = compose.onNodeWithTag("module-lockdown-settings")
            val inspect = compose.onNodeWithTag("module-lockdown-inspect")

            for (query in listOf("kill switch", localizedTitle)) {
                search.performTextReplacement(query)
                status.assertTextEquals(initialStatus)
                settings.assertHasClickAction()
                if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) inspect.assertDoesNotExist()
                else inspect.assertHasClickAction()
                compose.onNodeWithText(emptyLabel).assertDoesNotExist()
            }

            search.performTextReplacement("zzunrelated514key")
            status.assertDoesNotExist()
            settings.assertDoesNotExist()
            inspect.assertDoesNotExist()
            compose.onNodeWithText(emptyLabel).assertExists()
            assertEquals(request, LauncherManager.connectionRequestVersion())
        }
    }

    @Test fun localNetworkSearchOpensExistingVpnLanPreferenceWithoutEditingOrConnecting() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val request = LauncherManager.connectionRequestVersion()
        val before = MmkvManager.decodeSettingsString(AppConfig.PREF_VPN_BYPASS_LAN)
        ActivityScenario.launch(ModulesActivity::class.java).use {
            try {
                compose.onNodeWithTag("modules-search").performTextInput("local network access")
                compose.waitUntil(7_500) {
                    compose.onAllNodesWithTag("module-lan-vpn-preference").fetchSemanticsNodes().isNotEmpty()
                }
                clickReadySmartAction("module-open-lan-settings", "open existing LAN route setting")
                val actualLanSetting = compose.onNodeWithTag("vpn-lan-settings-target")
                compose.waitUntil(7_500) { runCatching { actualLanSetting.assertIsDisplayed() }.isSuccess }
                actualLanSetting.assertIsDisplayed()
                assertEquals(before, MmkvManager.decodeSettingsString(AppConfig.PREF_VPN_BYPASS_LAN))
                assertEquals(request, LauncherManager.connectionRequestVersion())
            } finally {
                instrumentation.runOnMainSync {
                    ActivityLifecycleMonitorRegistry.getInstance().getActivitiesInStage(Stage.RESUMED)
                        .filterIsInstance<com.v2ray.ang.ui.settings.SettingsActivity>()
                        .forEach { activity -> activity.finish() }
                }
            }
        }
    }

    @Test fun splitTunnelSearchOpensExistingPerAppSettingsWithoutConnectingOrEditing() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val request = LauncherManager.connectionRequestVersion()
        val enabled = MmkvManager.decodeSettingsBool(AppConfig.PREF_PER_APP_PROXY)
        val bypass = MmkvManager.decodeSettingsBool(AppConfig.PREF_BYPASS_APPS)
        val selection = MmkvManager.decodeSettingsStringSet(AppConfig.PREF_PER_APP_PROXY_SET)?.toSet()
        ActivityScenario.launch(ModulesActivity::class.java).use {
            try {
                compose.onNodeWithTag("modules-search").performTextInput("split tunneling")
                clickReadySmartAction("module-open-split-tunnel", "open existing app selection")
                compose.waitUntil(7_500) {
                    var found = false
                    instrumentation.runOnMainSync {
                        found = ActivityLifecycleMonitorRegistry.getInstance().getActivitiesInStage(Stage.RESUMED)
                            .any { activity -> activity is PerAppProxyActivity }
                    }
                    found
                }
                assertEquals(request, LauncherManager.connectionRequestVersion())
                assertEquals(enabled, MmkvManager.decodeSettingsBool(AppConfig.PREF_PER_APP_PROXY))
                assertEquals(bypass, MmkvManager.decodeSettingsBool(AppConfig.PREF_BYPASS_APPS))
                assertEquals(selection, MmkvManager.decodeSettingsStringSet(AppConfig.PREF_PER_APP_PROXY_SET)?.toSet())
            } finally {
                instrumentation.runOnMainSync {
                    ActivityLifecycleMonitorRegistry.getInstance().getActivitiesInStage(Stage.RESUMED)
                        .filterIsInstance<PerAppProxyActivity>().forEach(PerAppProxyActivity::finish)
                }
            }
        }
    }

    @Test fun troubleshootingSearchAndExplicitInspectionUseTheCurrentSelectionWithoutStartingAConnection() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val oldMode = settings.decodeString(AppConfig.PREF_MODE)
        val oldRoot = if (settings.containsKey(AppConfig.PREF_ROOT_MODE_ENABLE))
            settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE) else null
        val oldSelected = MmkvManager.getSelectServer()
        val key = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
            remarks = "Local troubleshooting fixture", server = "127.0.0.1", serverPort = "39003"))
        val record = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Udp443 to true)))
        try {
            assertTrue(settings.encode(ModulePreferenceRecord.KEY, record.encode()))
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_MODE, AppConfig.VPN))
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false))
            MmkvManager.setSelectServer("")
            val request = LauncherManager.connectionRequestVersion()
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                compose.onNodeWithTag("modules-search").performTextInput("troubleshoot")
                val result = compose.onNodeWithTag("module-troubleshooter-result")
                result.assertDoesNotExist()
                clickReadySmartAction("module-troubleshooter-inspect", "inspect empty local selection")
                compose.waitUntil(7_500) {
                    compose.onAllNodesWithTag("module-troubleshooter-result").fetchSemanticsNodes().isNotEmpty()
                }
                var noSelection = ""
                var qualified = ""
                scenario.onActivity {
                    noSelection = it.getString(R.string.module_troubleshooter_no_selection)
                    qualified = it.getString(R.string.module_troubleshooter_qualified)
                }
                result.assertTextEquals(noSelection)
                MmkvManager.setSelectServer(key)
                clickReadySmartAction("module-troubleshooter-inspect", "inspect owned local selection")
                compose.waitUntil(7_500) {
                    compose.onAllNodesWithTag("module-troubleshooter-result").fetchSemanticsNodes()
                        .any { node -> node.config[SemanticsProperties.Text].any { text -> text.text == qualified } }
                }
                result.assertTextEquals(qualified)
                assertEquals(request, LauncherManager.connectionRequestVersion())
                assertEquals(record.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
            }
        } finally {
            MmkvManager.tryRemoveServer(key)
            MmkvManager.setSelectServer(oldSelected.orEmpty())
            if (oldRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, oldRecord)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, oldMode)
            if (oldRoot == null) settings.removeValueForKey(AppConfig.PREF_ROOT_MODE_ENABLE)
            else MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, oldRoot)
        }
    }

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

    @Test fun importedProfileSmartPresetsPreviewWithoutOfferingApply() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val previousSelected = MmkvManager.getSelectServer()
        val imported = MmkvManager.encodeServerConfigWithRaw(
            "", ProfileItem(configType = EConfigType.CUSTOM, remarks = "Preview-only fixture"),
            """{"outbounds":[{"protocol":"freedom","tag":"untouched"}]}""",
        )
        val seeded = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Udp443 to true)))
        try {
            MmkvManager.setSelectServer(imported)
            assertTrue(settings.encode(ModulePreferenceRecord.KEY, seeded.encode()))
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("modules-switch-Udp443").fetchSemanticsNodes().isNotEmpty()
                }
                var adsUnavailable = ""
                var excludedReason = ""
                var adsUnchanged = ""
                var udpUnchanged = ""
                scenario.onActivity { activity ->
                    val savedOn = activity.getString(R.string.module_manager_saved_on)
                    val savedOff = activity.getString(R.string.module_manager_saved_off)
                    val keep = activity.getString(R.string.smart_preview_target_unchanged)
                    adsUnavailable = activity.getString(R.string.smart_preview_comparison,
                        savedOff, activity.getString(R.string.smart_preview_target_unavailable))
                    excludedReason = activity.getString(R.string.module_manager_raw_readonly)
                    adsUnchanged = activity.getString(R.string.smart_preview_comparison, savedOff, keep)
                    udpUnchanged = activity.getString(R.string.smart_preview_comparison, savedOn, keep)
                }
                val custom = compose.onNodeWithTag("smart-profile-Custom")
                custom.performScrollTo().assertIsSelected()
                for (preset in listOf("Performance", "Balanced", "Security", "Stability", "Custom", "Security")) {
                    compose.onNodeWithTag("smart-profile-$preset").performScrollTo()
                        .assert(SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.RadioButton))
                        .performClick().assertIsSelected()
                    val adsExcluded = preset == "Balanced" || preset == "Security"
                    if (adsExcluded) compose.waitUntil(5_000) {
                        compose.onAllNodesWithText(excludedReason).fetchSemanticsNodes().isNotEmpty()
                    }
                    compose.onNodeWithTag("smart-comparison-Ads").performScrollTo()
                        .assertTextEquals(if (adsExcluded) adsUnavailable else adsUnchanged)
                    val reason = compose.onNodeWithTag("smart-exclusion-Ads")
                    if (adsExcluded) reason.performScrollTo().assertTextEquals(excludedReason)
                    else reason.assertDoesNotExist()
                    compose.onNodeWithTag("smart-comparison-Udp443").performScrollTo().assertTextEquals(udpUnchanged)
                    assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
                    compose.onNodeWithTag("smart-apply").assertDoesNotExist()
                }
                scenario.recreate()
                compose.onNodeWithTag("smart-profile-Security").performScrollTo().assertIsSelected()
                assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
            }
        } finally {
            MmkvManager.tryRemoveServer(imported)
            previousSelected?.let(MmkvManager::setSelectServer)
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
        }
    }

    @Test fun smartApplyReviewCancellationConfirmationAndUndoUseActualButtons() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val previousSelected = MmkvManager.getSelectServer()
        val previousMode = settings.decodeString(AppConfig.PREF_MODE)
        val previousRoot = settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE)
        val originalSmart = requireNotNull(MmkvManager.withSmartRoutePreferences { _, store -> store.read() }) {
            "Smart UI: original Smart route record is unavailable"
        }
        val selected = MmkvManager.encodeServerConfig(
            "", ProfileItem(configType = EConfigType.SOCKS, remarks = "Smart apply UI fixture",
                server = "127.0.0.1", serverPort = "39002"),
        )
        val seeded = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Udp443 to true)))
        try {
            assertTrue(settings.encode(ModulePreferenceRecord.KEY, seeded.encode()))
            // The archive epoch deliberately is not serialized. Another test may already have
            // advanced it while restoring these same bytes. Capture the full production CAS token.
            val expectedBase = requireNotNull(MmkvManager.readModulePreferences(300)) {
                "Smart UI: seeded manual module record cannot be read"
            }
            assertEquals(seeded.encode(), expectedBase.encode())
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_MODE, AppConfig.VPN))
            assertTrue(MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false))
            MmkvManager.setSelectServer(selected)
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                clickReadySmartAction("smart-profile-Security", "select Security")
                clickReadySmartAction("smart-apply", "open the initial Apply review")
                compose.onNodeWithTag("smart-cancel").performClick()
                compose.onNodeWithTag("smart-confirm").assertDoesNotExist()
                val unchanged = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
                assertEquals(originalSmart, unchanged.version)
                clickReadySmartAction("smart-apply", "reopen the canceled Apply review")
                compose.onNodeWithTag("smart-confirm").performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("smart-undo").fetchSemanticsNodes().isNotEmpty()
                }
                val saved = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
                assertTrue(saved.version.choice?.values?.ads == true)
                assertTrue(saved.version.choice?.values?.trackers == true)
                assertTrue(saved.version.choice?.values?.udp443 == true)
                assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
                val requestBeforeRecreate = LauncherManager.connectionRequestVersion()
                scenario.recreate()
                // Recreate without relaunching the route. The real button must return only after
                // the fresh UI has revalidated the same committed receipt.
                clickReadySmartAction("smart-undo", "undo the first saved preset after Activity recreation")
                assertEquals(requestBeforeRecreate, LauncherManager.connectionRequestVersion())
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("smart-undo").fetchSemanticsNodes().isEmpty()
                }
                val restored = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
                assertEquals(originalSmart.choice, restored.version.choice)
                assertEquals(seeded.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
                // Undo disappears before refreshSmart() publishes the restored preview.
                clickReadySmartAction("smart-apply", "apply again after the Undo refresh")
                compose.onNodeWithTag("smart-confirm").performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("smart-remove").fetchSemanticsNodes().isNotEmpty()
                }
            }
            // A manual switch edit takes precedence but must not strand the saved
            // inactive preset. Reopen Modules and exercise the real Remove controls.
            assertEquals("Smart review, save, and Undo must not change the manual record", expectedBase,
                MmkvManager.readModulePreferences(300))
            val manual = requireNotNull(MmkvManager.updateModulePreferences(mapOf(Module.Udp443 to false), expectedBase)) {
                "Smart UI: exact manual module edit was rejected after saving the preset"
            }
            assertFalse(manual.values.udp443)
            val requestBeforeRemoval = LauncherManager.connectionRequestVersion()
            ActivityScenario.launch(ModulesActivity::class.java).use {
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("smart-remove").fetchSemanticsNodes().isNotEmpty()
                }
                compose.onNodeWithTag("smart-undo").assertDoesNotExist()
                val stateOnReopen = AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready
                val savedOnReopen = stateOnReopen.version
                assertTrue(savedOnReopen.choice?.values?.ads == true)
                assertEquals(manual.values, AndroidSmartRoutePolicy.savedValues(
                    savedOnReopen, stateOnReopen.binding,
                ))
                clickReadySmartAction("smart-remove", "review inactive choice removal after reopening Modules")
                compose.onNodeWithTag("smart-remove-cancel").performClick()
                assertEquals(savedOnReopen, (AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready).version)
                clickReadySmartAction("smart-remove", "reopen the canceled removal review")
                compose.onNodeWithTag("smart-remove-confirm").performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("smart-remove").fetchSemanticsNodes().isEmpty()
                }
                assertNull((AndroidSmartRuntime514.read(context) as AndroidSmartRuntime514.State.Ready).version.choice)
                assertEquals(manual.encode(), settings.decodeString(ModulePreferenceRecord.KEY))
                assertEquals(requestBeforeRemoval, LauncherManager.connectionRequestVersion())
            }
        } finally {
            MmkvManager.withSmartRoutePreferences { _, store ->
                val latest = store.read()
                if (latest != null && latest.choice != originalSmart.choice) {
                    store.replace(latest, originalSmart.choice) { true }
                }
            }
            MmkvManager.tryRemoveServer(selected)
            previousSelected?.let(MmkvManager::setSelectServer)
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, previousMode)
            MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, previousRoot)
        }
    }

    private fun clickReadySmartAction(tag: String, stage: String) {
        try {
            // A present-but-disabled action during a save is not ready to receive input.
            compose.waitUntil(5_000) {
                compose.onAllNodes(hasTestTag(tag) and isEnabled()).fetchSemanticsNodes().size == 1
            }
            compose.onNodeWithTag(tag).performScrollTo().assertIsDisplayed().assertIsEnabled().performClick()
        } catch (failure: AssertionError) {
            // The hosted summary shows only the first line of instrumentation failures.
            throw AssertionError("Smart UI: $stage ($tag): ${failure.message?.lineSequence()?.firstOrNull()}")
                .apply { initCause(failure) }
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
