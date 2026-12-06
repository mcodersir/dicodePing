package com.v2ray.ang.ui.modules

import android.content.ClipData
import android.content.ClipboardManager
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.assertTextEquals
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.test.core.app.ActivityScenario
import com.v2ray.ang.R
import org.junit.Rule
import org.junit.Test

class ModuleJsonStructure514IntegrationTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun explicitClipboardAndEngineRequiredTextNeverRendered() {
        val privateFixture = "fixture-value-never-rendered"
        val json = """{"outbounds":[{"type":"direct","tag":"$privateFixture"}]}"""
        ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
            try {
                scenario.onActivity { activity ->
                    requireNotNull(activity.getSystemService(ClipboardManager::class.java))
                        .setPrimaryClip(ClipData.newPlainText("fixture", json))
                }
                compose.onNodeWithTag("module-json-open").performScrollTo().performClick()
                val check = compose.onNodeWithTag("module-json-check")
                check.assertIsNotEnabled()
                compose.onNodeWithTag("module-json-core-SingBox").performClick()
                check.assertIsNotEnabled() // The nonempty clipboard isn't implicitly read.
                compose.onNodeWithTag("module-json-paste").performScrollTo().performClick()
                compose.waitUntil(5_000) { runCatching { check.assertIsEnabled(); true }.getOrDefault(false) }
                compose.onNodeWithText(privateFixture, substring = true).assertDoesNotExist()
                check.performClick()
                var expected = ""
                scenario.onActivity { expected = it.getString(R.string.module_json_pass) }
                val result = compose.onNodeWithTag("module-json-result")
                compose.waitUntil(5_000) { runCatching { result.assertTextEquals(expected); true }.getOrDefault(false) }
                compose.onNodeWithText(privateFixture, substring = true).assertDoesNotExist()
                check.assertIsNotEnabled() // Raw input is removed after checking.
                compose.onNodeWithTag("module-json-close").performClick()
                compose.onNodeWithTag("module-json-open").performScrollTo().performClick()
                check.assertIsNotEnabled() // Neither clipboard nor previous core selection is restored.
                compose.onNodeWithTag("module-json-paste").performScrollTo().performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("module-json-loaded").fetchSemanticsNodes().size == 1
                }
                check.assertIsNotEnabled()
                compose.onNodeWithTag("module-json-core-SingBox").performClick()
                check.assertIsEnabled()
                compose.onNodeWithTag("module-json-close").performClick()
                scenario.recreate()
                compose.onNodeWithTag("module-json-result").assertDoesNotExist()
            } finally {
                scenario.onActivity { activity ->
                    requireNotNull(activity.getSystemService(ClipboardManager::class.java)).clearPrimaryClip()
                }
            }
        }
    }
}
