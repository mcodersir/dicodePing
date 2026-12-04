package com.v2ray.ang.ui.modules

import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.test.core.app.ActivityScenario
import com.tencent.mmkv.MMKV
import com.v2ray.ang.core.ConnectionAdBlock
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

class ModulesActivityTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun accessibleSearchAndSwitchSaveOnlyTheLegacyPreference() {
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val key = ConnectionAdBlock.UDP443_SETTING
        val prior = if (settings.containsKey(key)) settings.decodeBool(key) else null
        try {
            settings.encode(key, false)
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                compose.onNodeWithTag("modules-search").performTextInput("۴۴۳")
                val udp = compose.onNodeWithTag("modules-switch-Udp443")
                udp.performScrollTo()
                    .assert(SemanticsMatcher.expectValue(SemanticsProperties.Role, Role.Switch))
                    .assertIsOff().performClick().assertIsOn()
                compose.onNodeWithTag("modules-switch-Ads").assertDoesNotExist()
                assertTrue(settings.decodeBool(key))
                scenario.recreate()
                compose.onNodeWithTag("modules-switch-Udp443").performScrollTo().assertIsOn()
            }
        } finally {
            if (prior == null) settings.removeValueForKey(key) else settings.encode(key, prior)
        }
    }
}
