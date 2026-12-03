package com.v2ray.ang.ui.main

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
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
import com.v2ray.ang.ui.compose.LocalGlassAppearance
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
                            locationText = "",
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
}
