package com.v2ray.ang.ui

import com.v2ray.ang.R
import com.v2ray.ang.extension.toSpeedString
import com.v2ray.ang.extension.toTrafficString
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.main.WHATS_NEW_VERSION
import com.v2ray.ang.ui.main.shouldStackServerActions
import com.v2ray.ang.ui.main.shouldUseDoubleColumn
import com.v2ray.ang.ui.main.whatsNewSections
import com.v2ray.ang.ui.settings.OptionalCoreSplitCatalogReader
import com.v2ray.ang.ui.settings.OptionalCoreSplitDelivery
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.net.URI

class Release5191FeaturesTest {

    @Test
    fun whatsNewDialogTargets5191WithSeparateFeaturesAndFixesSections() {
        assertEquals("5.1.92", WHATS_NEW_VERSION)
        assertEquals(2, whatsNewSections.size)
        assertEquals(R.string.whats_new_section_features, whatsNewSections[0].titleRes)
        assertEquals(R.string.whats_new_section_fixes, whatsNewSections[1].titleRes)
        assertTrue(whatsNewSections[0].items.isNotEmpty())
        assertTrue(whatsNewSections[1].items.isNotEmpty())
    }

    @Test
    fun optionalSplitCatalogAndDeliverySupport5191AndGithubHosts() {
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("5.1.92", "5.1.92"))
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("5.1.92", "5.1.92-dev"))
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("v5.1.92", "5.1.92"))
        assertFalse(OptionalCoreSplitCatalogReader.versionsMatch("5.1.92", "5.1.91"))

        assertTrue(
            OptionalCoreSplitDelivery.permitted(
                URI("https://github-releases.githubusercontent.com/12345/split.apk"),
                initial = false,
            )
        )
        assertTrue(
            OptionalCoreSplitDelivery.permitted(
                URI("https://media.githubusercontent.com/media/mcodersir/dicodePing/split.apk"),
                initial = false,
            )
        )
    }

    @Test
    fun fontScaleSanitizationAndResponsiveLayoutThresholdsWorkCleanly() {
        assertEquals(0.85f, MmkvManager.sanitizeAppFontScale(0.5f))
        assertEquals(1.45f, MmkvManager.sanitizeAppFontScale(2.2f))
        assertEquals(1.0f, MmkvManager.sanitizeAppFontScale(Float.NaN))
        assertEquals(1.15f, MmkvManager.sanitizeAppFontScale(1.15f))

        assertTrue(shouldUseDoubleColumn(true, availableWidthDp = 480f, fontScale = 1.0f))
        assertFalse(shouldUseDoubleColumn(true, availableWidthDp = 360f, fontScale = 1.0f))
        assertFalse(shouldUseDoubleColumn(true, availableWidthDp = 480f, fontScale = 1.3f))

        assertTrue(shouldStackServerActions(availableWidthDp = 320f, fontScale = 1.0f))
        assertTrue(shouldStackServerActions(availableWidthDp = 400f, fontScale = 1.25f))
        assertFalse(shouldStackServerActions(availableWidthDp = 400f, fontScale = 1.0f))
    }

    @Test
    fun trafficAndSpeedStringsAreWrappedInLtrIsolates() {
        val traffic = 1048576L.toTrafficString()
        val speed = 1048576L.toSpeedString()
        assertTrue(traffic.startsWith("\u2066") && traffic.endsWith("\u2069"))
        assertTrue(speed.startsWith("\u2066") && speed.endsWith("\u2069"))
        assertTrue(speed.contains("/s"))
    }
}
