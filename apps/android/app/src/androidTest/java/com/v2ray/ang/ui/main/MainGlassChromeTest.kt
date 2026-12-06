package com.v2ray.ang.ui.main

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.res.stringResource
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.test.assertCountEquals
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onAllNodesWithContentDescription
import androidx.compose.ui.test.onNodeWithContentDescription
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.dp
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.GlassScene
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.SettingsListItem
import com.v2ray.ang.ui.compose.ToastType
import com.v2ray.ang.ui.compose.sceneColors
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test

class MainGlassChromeTest {
    @get:Rule val compose = createComposeRule()

    @Test
    fun compactHeaderOpensFoxAndSearchRemainsInOverflow() {
        var foxOpened = 0
        val strings = InstrumentationRegistry.getInstrumentation().targetContext
        compose.setContent {
            var searching by remember { mutableStateOf(false) }
            MaterialTheme {
                CompositionLocalProvider(LocalGlassAppearance provides true) {
                    Box(Modifier.width(320.dp)) {
                        MainTopBar(
                            isLoading = false,
                            showSearch = searching,
                            searchQuery = "",
                            onSearchQueryChange = {},
                            onSearchClose = { searching = false },
                            onSearchToggle = { searching = it },
                            onMenuClick = {},
                            isAutoConnecting = false,
                            onSmartConnect = {},
                            onAction = {},
                            onMoreMenuAction = {},
                            onFox = { foxOpened++ },
                        )
                    }
                }
            }
        }
        val fox = strings.getString(R.string.fox_title)
        compose.onNodeWithContentDescription(fox).assertIsDisplayed().performClick()
        compose.runOnIdle { assertEquals(1, foxOpened) }
        compose.onAllNodesWithContentDescription(strings.getString(R.string.acc_search)).assertCountEquals(0)
        compose.onNodeWithContentDescription(strings.getString(R.string.acc_more)).performClick()
        compose.onNodeWithText(strings.getString(R.string.menu_item_search)).performClick()
        compose.onAllNodesWithContentDescription(fox).assertCountEquals(0)
        compose.onNodeWithContentDescription(strings.getString(R.string.acc_back)).performClick()
        compose.onNodeWithContentDescription(fox).assertIsDisplayed()
    }

    @Test
    fun floatingStatusRemainsReadableAndClickableWithTraffic() {
        var taps = 0
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(LocalGlassAppearance provides true) {
                    Box(Modifier.width(320.dp)) {
                        MainBottomBar(
                            pingText = "Connected",
                            countryCode = null,
                            trafficText = "↑ 100.0 MB  ↓ 100.0 MB",
                            onClick = { taps++ },
                        )
                    }
                }
            }
        }
        compose.onNode(hasClickAction() and hasText("Connected")).assertIsDisplayed().performClick()
        compose.onNodeWithText("↑ 100.0 MB  ↓ 100.0 MB").assertIsDisplayed()
        compose.runOnIdle { assertEquals(1, taps) }
    }

    @Test
    fun glassScenePickerKeepsLegacyDefaultAndSupportsAChoiceAt320dp() {
        assertEquals(GlassScene.Default, GlassScene.fromStored("classic"))
        assertEquals(GlassScene.Default, GlassScene.fromStored("glass"))
        assertEquals(GlassScene.Default, GlassScene.fromStored("unknown"))
        for (dark in listOf(false, true)) {
            val palettes = GlassScene.entries.map { sceneColors(it, dark) }
            assertEquals(GlassScene.entries.size, palettes.map { it.background }.toSet().size)
            for (palette in palettes) {
                val visible = palette.onSurface.luminance()
                val backdrop = palette.surface.luminance()
                check((maxOf(visible, backdrop) + .05f) / (minOf(visible, backdrop) + .05f) >= 4.5f)
            }
        }

        val strings = InstrumentationRegistry.getInstrumentation().targetContext
        var selected = GlassScene.Default
        compose.setContent {
            var scene by remember { mutableStateOf(selected) }
            MaterialTheme(colorScheme = sceneColors(scene, true)) {
                CompositionLocalProvider(LocalGlassAppearance provides true) {
                    Box(Modifier.width(320.dp)) {
                        SettingsListItem(
                            title = stringResource(R.string.dicode_glass_scene_title),
                            entries = GlassScene.entries.map { stringResource(it.title) },
                            values = GlassScene.entries.map { it.key },
                            selectedValue = scene.key,
                            onSelected = { key ->
                                scene = GlassScene.fromStored(key)
                                selected = scene
                            },
                        )
                    }
                }
            }
        }
        compose.onNodeWithText(strings.getString(R.string.dicode_glass_scene_title)).performClick()
        compose.onNodeWithText(strings.getString(R.string.dicode_glass_scene_aquatic)).assertIsDisplayed().performClick()
        compose.runOnIdle { assertEquals(GlassScene.Aquatic, selected) }
        compose.onNodeWithText(strings.getString(R.string.dicode_glass_scene_aquatic)).assertIsDisplayed()
    }

    @Test
    fun glassWarningHasAccessibleSeverityAndDismissAction() {
        val strings = InstrumentationRegistry.getInstrumentation().targetContext
        var acknowledged = false
        compose.setContent {
            var visible by remember { mutableStateOf(true) }
            MaterialTheme {
                if (visible) GlassAlertDialog(
                    onDismissRequest = { visible = false },
                    kind = ToastType.WARNING,
                    title = { Text("Notice test") },
                    confirmButton = {
                        TextButton(onClick = { acknowledged = true; visible = false }) {
                            Text("Continue test")
                        }
                    },
                )
            }
        }
        compose.onNodeWithContentDescription(strings.getString(R.string.dicode_notice_warning)).assertIsDisplayed()
        compose.onNodeWithText("Continue test").performClick()
        compose.runOnIdle { assertEquals(true, acknowledged) }
        compose.onAllNodesWithContentDescription(strings.getString(R.string.dicode_notice_warning)).assertCountEquals(0)
    }
}
