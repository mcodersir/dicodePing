package com.v2ray.ang.ui.main

import android.content.res.Configuration
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.SemanticsActions
import androidx.compose.ui.test.assertCountEquals
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasClickAction
import androidx.compose.ui.test.hasText
import androidx.compose.ui.test.isDialog
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performSemanticsAction
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import com.v2ray.ang.dto.ConnectionTestResult
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import java.util.Locale
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

class MainConnectionStatusTest {
    @get:Rule val compose = createComposeRule()

    private val address = "2001:0db8:0042:0000:1234:5678:9abc:def0"
    private val traffic = "↑ 100.0 MB  ↓ 100.0 MB"

    @Composable
    private fun SetStatus(fontScale: Float, onTest: () -> Unit = {}) {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        val target = instrumentation.targetContext
        val fa = Locale.forLanguageTag("fa")
        val localized = target.createConfigurationContext(Configuration(target.resources.configuration).apply {
            setLocale(fa)
            setLayoutDirection(fa)
        })
        CompositionLocalProvider(
            LocalContext provides localized,
            LocalLayoutDirection provides LayoutDirection.Rtl,
            LocalDensity provides Density(LocalDensity.current.density, fontScale),
            LocalGlassAppearance provides true,
        ) {
            MaterialTheme {
                Box(Modifier.width(320.dp)) {
                    MainConnectionStatus(
                        compactStatus = stringResource(R.string.connection_status_connected_short),
                        fullStatus = "اتصال برقرار شد",
                        result = ConnectionTestResult(delayMillis = 120L, country = "de", ipAddress = address),
                        trafficText = traffic,
                        isRunning = true,
                        isTesting = false,
                        onTest = onTest,
                    )
                }
            }
        }
    }

    @Test
    fun fullIpv6IsOnlyInDetailsAndRetestRemainsAvailable() {
        var retestCount = 0
        compose.setContent { SetStatus(fontScale = 1f) { retestCount++ } }

        compose.onAllNodesWithText(address, useUnmergedTree = true).assertCountEquals(0)
        assertStatusTextFullyVisible("متصل")
        assertStatusTextFullyVisible("DE")
        assertStatusTextFullyVisible(traffic)
        compose.onNode(hasClickAction() and hasText("متصل")).assertIsDisplayed().performClick()

        compose.onNode(isDialog()).assertIsDisplayed()
        compose.onNodeWithText("جزئیات اتصال").assertIsDisplayed()
        compose.onNodeWithText(address).assertIsDisplayed()
        compose.onNodeWithText("کپی آدرس آی‌پی").assertIsDisplayed()
        compose.onNodeWithText("بررسی دوباره").performClick()
        compose.runOnIdle { assertEquals(1, retestCount) }
        compose.onNodeWithText("بستن").performClick()
        compose.onAllNodesWithText(address, useUnmergedTree = true).assertCountEquals(0)
    }

    @Test
    fun largePersianTextStacksWithoutHidingTrafficOrCountry() {
        compose.setContent { SetStatus(fontScale = 1.7f) }
        assertStatusTextFullyVisible("متصل")
        assertStatusTextFullyVisible("DE")
        assertStatusTextFullyVisible(traffic)
        compose.onAllNodesWithText(address, useUnmergedTree = true).assertCountEquals(0)
    }

    @Test
    fun acceptsOnlyAsciiCountryCodesWithoutChangingTheirMeaning() {
        assertEquals("DE", connectionCountryCode("de"))
        for (invalid in listOf(null, "IRN", "../", "۱ر", "..", " d")) assertNull(connectionCountryCode(invalid))
    }

    private fun assertStatusTextFullyVisible(text: String) {
        val result = mutableListOf<TextLayoutResult>()
        compose.onNodeWithText(text, useUnmergedTree = true)
            .assertIsDisplayed()
            .performSemanticsAction(SemanticsActions.GetTextLayoutResult) {
                assertTrue("No layout result for $text", it(result))
            }
        assertTrue("No layout result for $text", result.isNotEmpty())
        val metrics = result.joinToString { "size=${it.size}, constraints=${it.layoutInput.constraints}, " +
            "widthOverflow=${it.didOverflowWidth}, heightOverflow=${it.didOverflowHeight}" }
        assertFalse("Text overflow at 320dp: $text ($metrics)", result.any { it.hasVisualOverflow })
    }
}
