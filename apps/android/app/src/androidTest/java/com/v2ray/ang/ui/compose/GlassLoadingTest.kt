package com.v2ray.ang.ui.compose

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.SemanticsProperties
import androidx.compose.ui.test.SemanticsMatcher
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test

class GlassLoadingTest {
    @get:Rule val compose = createComposeRule()

    @Test
    fun rtlTitleKeepsHeightAndLoadingIsIndeterminate() {
        val busy = mutableStateOf(false)
        val loading = SemanticsMatcher.expectValue(
            SemanticsProperties.ProgressBarRangeInfo, ProgressBarRangeInfo.Indeterminate
        )
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalGlassAppearance provides true,
                    LocalLayoutDirection provides LayoutDirection.Rtl,
                ) {
                    Box(Modifier.width(320.dp)) {
                        AppTopBar(title = "پنل پروفایل", onBackClick = {}, isLoading = busy.value)
                    }
                }
            }
        }
        val original = compose.onNodeWithText("پنل پروفایل").fetchSemanticsNode().boundsInRoot
        compose.onNode(loading).assertDoesNotExist()
        compose.runOnIdle { busy.value = true }
        compose.onNode(loading).assertIsDisplayed()
        val whileLoading = compose.onNodeWithText("پنل پروفایل").fetchSemanticsNode().boundsInRoot
        assertEquals(original.top, whileLoading.top, 0.5f)
        assertEquals(original.height, whileLoading.height, 0.5f)
        compose.runOnIdle { busy.value = false }
        compose.onNode(loading).assertDoesNotExist()
    }
}
