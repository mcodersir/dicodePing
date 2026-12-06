package com.v2ray.ang.ui.main

import android.content.Context
import android.webkit.WebView
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

class FoxLoginWebViewHostTest {
    private class CountedWebView(context: Context) : WebView(context) {
        var destroys = 0

        override fun destroy() {
            assertNull(parent)
            destroys++
            super.destroy()
        }
    }

    @Test
    fun rendererExitDetachesAndDestroysOnlyTheOwnedViewOnce() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        instrumentation.runOnMainSync {
            val context = instrumentation.targetContext
            val owner = FoxLoginWebViewHost(context)
            val otherOwner = FoxLoginWebViewHost(context)
            val browser = CountedWebView(context)
            val other = CountedWebView(context)
            owner.attachBrowser(browser)
            otherOwner.attachBrowser(other)
            try {
                assertFalse(owner.releaseBrowser(other))
                assertTrue(owner.releaseBrowser(browser))
                assertFalse(owner.releaseBrowser(browser))
                assertNull(owner.browser)
                assertEquals(0, owner.childCount)
                assertEquals(1, browser.destroys)
                assertSame(otherOwner, other.parent)
                assertEquals(0, other.destroys)
            } finally {
                owner.releaseBrowser(browser)
                otherOwner.releaseBrowser(other)
            }
        }
    }

    @Test
    fun normalDisposalRunsWebCleanupBeforeDestroy() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        instrumentation.runOnMainSync {
            val context = instrumentation.targetContext
            val owner = FoxLoginWebViewHost(context)
            val browser = CountedWebView(context)
            owner.attachBrowser(browser)
            var cleanups = 0
            assertTrue(owner.releaseBrowser(browser) {
                assertNull(browser.parent)
                assertEquals(0, browser.destroys)
                cleanups++
            })
            assertFalse(owner.releaseBrowser(browser) { cleanups++ })
            assertEquals(1, cleanups)
            assertEquals(1, browser.destroys)
        }
    }
}
