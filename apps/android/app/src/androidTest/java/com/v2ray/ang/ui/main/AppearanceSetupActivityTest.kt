package com.v2ray.ang.ui.main

import android.Manifest
import android.os.Build
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.handler.MmkvManager
import com.tencent.mmkv.MMKV
import org.junit.Assert.*
import org.junit.Rule
import org.junit.Test

class AppearanceSetupActivityTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun upgradeShowsOnceAndSkipPreservesPreferences() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val booleanKeys = listOf(APPEARANCE_SETUP_503, ONBOARDING_514, ConnectionAdBlock.SETTING, AppConfig.PREF_DICODE_AUTO_TEST)
        val priorBooleans = booleanKeys.associateWith { key ->
            if (settings.containsKey(key)) settings.decodeBool(key) else null
        }
        val prompts = AppConfig.PREF_TELEGRAM_PROMPT_COUNT
        val priorPrompts = if (settings.containsKey(prompts)) settings.decodeInt(prompts) else null
        val theme = MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT)
        val previousRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        try {
            MmkvManager.encodeSettings(APPEARANCE_SETUP_503, true)
            MmkvManager.encodeSettings(ONBOARDING_514, false)
            MmkvManager.encodeSettings(ConnectionAdBlock.SETTING, true)
            MmkvManager.encodeSettings(AppConfig.PREF_DICODE_AUTO_TEST, false)
            MmkvManager.encodeSettings(prompts, 3)
            if (Build.VERSION.SDK_INT >= 33) {
                val instrumentation = InstrumentationRegistry.getInstrumentation()
                instrumentation.uiAutomation.grantRuntimePermission(
                    instrumentation.targetContext.packageName, Manifest.permission.POST_NOTIFICATIONS,
                )
            }
            ActivityScenario.launch(MainActivity::class.java).use { scenario ->
                compose.onNodeWithTag("onboarding-next").assertIsDisplayed()
                val originalLanguage = MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE)
                compose.onNodeWithTag("onboarding-language").performClick()
                compose.onNodeWithTag("onboarding-language-fa").performScrollTo().performClick()
                compose.onNodeWithText("به دیکد پینگ خوش آمدی").assertIsDisplayed()
                compose.onNodeWithTag("onboarding-next").performClick()
                compose.onNodeWithTag("onboarding-module-Ads").performScrollTo().performClick()
                // Opt-ins are only written when Finish is selected, not while previewing or skipping.
                assertTrue(MmkvManager.decodeSettingsBool(ConnectionAdBlock.SETTING, false))
                compose.onNodeWithTag("onboarding-keep").performClick()
                assertTrue(MmkvManager.decodeSettingsBool(ONBOARDING_514, false))
                assertTrue(MmkvManager.decodeSettingsBool(ConnectionAdBlock.SETTING, false))
                assertEquals(theme, MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT))
                assertEquals(originalLanguage, MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE))
                scenario.recreate()
                compose.onNodeWithTag("onboarding-next").assertDoesNotExist()
            }
        } finally {
            if (previousRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, previousRecord)
            priorBooleans.forEach { (key, value) ->
                if (value == null) settings.removeValueForKey(key) else settings.encode(key, value)
            }
            if (priorPrompts == null) settings.removeValueForKey(prompts) else settings.encode(prompts, priorPrompts)
        }
    }
}
