package com.v2ray.ang.receiver

import android.content.ComponentName
import android.os.Build
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Only checks the notification entry points; does not launch or connect a VPN. */
@Suppress("DEPRECATION")
class VpnNotificationActionNativeTest {
    @Test
    fun actionsAreExplicitDistinctImmutableAndUseOnlyThePrivateReceiver() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val component = ComponentName(context, VpnNotificationActionReceiver::class.java)
        val info = context.packageManager.getReceiverInfo(component, 0)
        assertFalse(info.exported)
        assertEquals("${context.packageName}:daemon", info.processName)

        val version = "fixture-request-version"
        val stop = VpnNotificationActionReceiver.actionIntent(context, null)
        val restart = VpnNotificationActionReceiver.actionIntent(context, version)
        assertEquals(component, stop.component)
        assertEquals(component, restart.component)
        assertNotEquals(stop.action, restart.action)
        assertEquals(restart.action, VpnNotificationActionReceiver.actionIntent(context, "").action)
        assertNull(stop.extras)
        assertEquals(listOf(version), restart.extras!!.keySet().map { restart.getStringExtra(it) })

        val stopAction = VpnNotificationActionReceiver.pendingIntent(context, 18001, null)
        val restartAction = VpnNotificationActionReceiver.pendingIntent(context, 18001, version)
        try {
            assertNotEquals(stopAction, restartAction)
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
                assertTrue(stopAction.isImmutable)
                assertTrue(restartAction.isImmutable)
            }
        } finally {
            stopAction.cancel()
            restartAction.cancel()
        }
    }
}
