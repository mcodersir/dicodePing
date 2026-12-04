package com.v2ray.ang.ui.settings

import android.content.res.Configuration
import android.os.Process
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.handler.MmkvManager
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertSame
import org.junit.Rule
import org.junit.Test

class SettingsLanguageActivityTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test
    fun settingsSwitchesEnglishToPersianInTheSameProcessWithoutDiscardingSettingsPage() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val context = instrumentation.targetContext
        fun label(language: String, id: Int): String =
            context.createConfigurationContext(Configuration(context.resources.configuration).apply {
                setLocale(Locale.forLanguageTag(language))
            }).getString(id)
        val previous = MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE) ?: "auto"
        val previousTheme = MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT)
        ActivityScenario.launch(SettingsActivity::class.java).use { scenario ->
            try {
                // AppCompat needs a started delegate to apply the per-app locale on Android 13+.
                // Set the English fixture after launch, not before any Activity exists.
                scenario.onActivity { AppLocaleManager.setApplicationLanguage("en") }
                val basic = compose.onNodeWithText(label("en", R.string.dicode_settings_basic))
                compose.waitUntil(10_000) {
                    basic.runCatching { fetchSemanticsNode(); true }.getOrDefault(false)
                }
                assertEquals("English setup did not persist the explicit locale", "en",
                    MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE))
                basic.performClick()
                val picker = compose.onNodeWithTag("settings-language")
                picker.performScrollTo()
                    .assertTextContains(label("en", R.string.title_language))
                    .performClick()
                val en = compose.onNodeWithTag("settings-language-en")
                en.performScrollTo().assertTextContains("English").assertTextContains("en")
                try {
                    en.assertIsSelected()
                } catch (error: AssertionError) {
                    throw AssertionError("Picker did not mark the explicit English fixture as selected", error)
                }
                compose.onNodeWithTag("locale-marker-neutral-en", useUnmergedTree = true).assertIsDisplayed()

                val fa = compose.onNodeWithTag("settings-language-fa")
                fa.performScrollTo().assertTextContains("فارسی").assertTextContains("fa")
                compose.onNodeWithTag("locale-marker-neutral-fa", useUnmergedTree = true).assertIsDisplayed()
                val processId = Process.myPid()
                val before = context.applicationContext

                fa.performClick()
                // No explicit recreate or relaunch: the existing settings route updates after this tap.
                compose.waitUntil(10_000) {
                    compose.onNodeWithText(label("fa", R.string.title_language))
                        .runCatching { fetchSemanticsNode(); true }.getOrDefault(false)
                }
                picker.performScrollTo().assertTextContains(label("fa", R.string.title_language))
                scenario.onActivity { activity ->
                    assertEquals("fa", activity.resources.configuration.locales[0].language)
                    assertEquals(android.view.View.LAYOUT_DIRECTION_RTL, activity.resources.configuration.layoutDirection)
                    assertSame(before, activity.application)
                    assertEquals(processId, Process.myPid())
                }
                assertEquals("fa", MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE))
                assertEquals(previousTheme, MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT))
                picker.performClick()
                val persianSelection = compose.onNodeWithTag("settings-language-fa").performScrollTo()
                try {
                    persianSelection.assertIsSelected()
                } catch (error: AssertionError) {
                    throw AssertionError("Reopened picker did not mark Persian as selected", error)
                }
            } finally {
                scenario.onActivity { AppLocaleManager.setApplicationLanguage(previous) }
            }
        }
    }
}
