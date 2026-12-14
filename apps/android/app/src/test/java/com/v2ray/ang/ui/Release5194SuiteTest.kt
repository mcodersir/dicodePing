package com.v2ray.ang.ui

import com.v2ray.ang.R
import com.v2ray.ang.ui.main.WHATS_NEW_VERSION
import com.v2ray.ang.ui.main.whatsNewSections
import com.v2ray.ang.ui.settings.OptionalCoreInstallReceiver
import com.v2ray.ang.ui.settings.OptionalCoreSplitCatalogReader
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class Release5194SuiteTest {

    @Test
    fun versionAndWhatsNew5194EntriesAreWired() {
        assertEquals("5.1.94", WHATS_NEW_VERSION)
        assertEquals(2, whatsNewSections.size)
        assertTrue(whatsNewSections[0].items.contains(R.string.whats_new_5194_feature_fox_auto_warp))
        assertTrue(whatsNewSections[1].items.contains(R.string.whats_new_5194_fix_mozilla_signin_tunnel))
        assertTrue(whatsNewSections[1].items.contains(R.string.whats_new_5194_fix_pending_intent_security))
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("5.1.94", "5.1.94-android9"))
    }

    @Test
    fun optionalCoreInstallReceiverIsExplicitComponentClass() {
        assertEquals(
            "com.v2ray.ang.ui.settings.OptionalCoreInstallReceiver",
            OptionalCoreInstallReceiver::class.java.name,
        )
    }
}
