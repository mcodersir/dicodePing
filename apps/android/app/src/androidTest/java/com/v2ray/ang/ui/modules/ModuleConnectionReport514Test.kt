package com.v2ray.ang.ui.modules

import android.content.Intent
import android.net.Uri
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performScrollTo
import androidx.compose.ui.test.performTextInput
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.util.ConnectionReportShare
import java.io.File
import java.util.zip.ZipInputStream
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test

class ModuleConnectionReport514Test {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun availableFromModulesAndRealChooserOnlyOffersAllowlistedArchive() {
        val ctx = InstrumentationRegistry.getInstrumentation().targetContext
        ActivityScenario.launch(ModulesActivity::class.java).use {
            compose.onNodeWithTag("modules-search").performTextInput("report")
            compose.onNodeWithTag("modules-share-connection-report").performScrollTo().assertIsEnabled()
        }

        // Prepare the same real intent as both user-facing actions, without sending to a recipient.
        val chooser = runBlocking { ConnectionReportShare.prepare(ctx) }
        assertEquals(Intent.ACTION_CHOOSER, chooser.action)
        @Suppress("DEPRECATION")
        val send = requireNotNull(chooser.getParcelableExtra<Intent>(Intent.EXTRA_INTENT))
        assertEquals(Intent.ACTION_SEND, send.action)
        assertEquals("application/zip", send.type)
        assertTrue(send.flags and Intent.FLAG_GRANT_READ_URI_PERMISSION != 0)
        assertEquals(0, send.flags and (Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION))
        @Suppress("DEPRECATION")
        val uri = requireNotNull(send.getParcelableExtra<Uri>(Intent.EXTRA_STREAM))
        assertEquals("content", uri.scheme)
        assertEquals("${ctx.packageName}.cache", uri.authority)
        assertEquals(uri, send.clipData?.getItemAt(0)?.uri)
        val localName = send.getStringExtra(Intent.EXTRA_TITLE).orEmpty()
        assertTrue(localName.matches(Regex("DicodePing-connection-report-[0-9-]+[.]zip")))
        try {
            val names = mutableListOf<String>()
            ZipInputStream(requireNotNull(ctx.contentResolver.openInputStream(uri))).use { zip ->
                while (true) {
                    val entry = zip.nextEntry ?: break
                    names += entry.name
                    zip.closeEntry()
                }
            }
            assertEquals(listOf("summary.txt", "connection-events.txt", "README.txt"), names)
        } finally {
            File(File(ctx.cacheDir, "shared_logs"), localName).delete()
        }
    }
}
