package com.v2ray.ang.ui.settings

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test

class OptionalAndroidCoresTest {
    @get:Rule val compose = createComposeRule()
    private val context get() = InstrumentationRegistry.getInstrumentation().targetContext
    private fun text(id: Int) = compose.onNodeWithText(context.getString(id))

    @Test
    fun rtlCancelOnlyStopsAetherTransferAndThenAllowsRetry() {
        val phase = mutableStateOf(OptionalCorePhase.DOWNLOADING)
        var cancelCalls = 0
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalGlassAppearance provides true,
                    LocalLayoutDirection provides LayoutDirection.Rtl,
                ) {
                    Box(Modifier.width(320.dp)) {
                        OptionalCoreDownloadCard(
                            OptionalCoreOffer.AVAILABLE, phase.value, 0.4f,
                            onPrimaryAction = { error("Disabled primary action") },
                            onCancel = { cancelCalls++; phase.value = OptionalCorePhase.CANCELED },
                        )
                    }
                }
            }
        }
        compose.onNodeWithText(context.getString(R.string.dicode_optional_progress, 40)).assertIsDisplayed()
        text(R.string.optional_split_downloading).assertIsNotEnabled()
        text(R.string.dicode_optional_cancel).assertIsDisplayed().performClick()
        text(R.string.dicode_optional_cancel).assertDoesNotExist()
        text(R.string.dicode_optional_canceled).assertIsDisplayed()
        text(R.string.optional_split_download).assertIsEnabled()
        text(R.string.dicode_optional_download_full).assertDoesNotExist()
        compose.runOnIdle { assertEquals(1, cancelCalls) }
    }

    @Test
    fun onlyVerifiedSupportedArtifactCanOfferInstallAction() {
        val offer = mutableStateOf(OptionalCoreOffer.NOT_PUBLISHED)
        val phase = mutableStateOf(OptionalCorePhase.READY)
        var installs = 0
        compose.setContent {
            MaterialTheme {
                OptionalCoreDownloadCard(
                    offer.value, phase.value, 1f,
                    onPrimaryAction = { installs++; phase.value = OptionalCorePhase.FAILED },
                    onCancel = { error("Unexpected cancellation") },
                )
            }
        }
        text(R.string.optional_split_not_published).assertIsDisplayed()
        text(R.string.optional_split_confirm_action).assertDoesNotExist()
        text(R.string.dicode_optional_download_full).assertDoesNotExist()
        compose.runOnIdle { offer.value = OptionalCoreOffer.INCOMPATIBLE }
        text(R.string.optional_split_incompatible).assertIsDisplayed()
        text(R.string.optional_split_confirm_action).assertDoesNotExist()
        compose.runOnIdle { offer.value = OptionalCoreOffer.AVAILABLE }
        text(R.string.optional_split_confirm_action).assertIsDisplayed().performClick()
        text(R.string.optional_split_confirm_action).assertDoesNotExist()
        text(R.string.optional_split_failed).assertIsDisplayed()
        text(R.string.optional_split_retry).assertIsEnabled()
        compose.runOnIdle { assertEquals(1, installs) }
    }
}
