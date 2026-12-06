package com.v2ray.ang.ui.shortcuts

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.net.VpnService
import androidx.lifecycle.Lifecycle
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.receiver.FoxRouteWidgetProvider
import com.v2ray.ang.service.FoxQuickSettingsTileService
import com.v2ray.ang.service.LastRouteQuickSettingsTileService
import org.junit.Assert.*
import org.junit.Test

/** Isolated device only. Does not grant OS permission, start a VPN or sign in. */
@Suppress("DEPRECATION")
class RouteShortcutNativeTest {
    private val context get() = InstrumentationRegistry.getInstrumentation().targetContext
    private val pm get() = context.packageManager

    @Test
    fun widgetAndDistinctSystemProtectedTilesAreDeclaredAndPrivateEntryIsNotExported() {
        val widget = pm.getReceiverInfo(ComponentName(context, FoxRouteWidgetProvider::class.java), PackageManager.GET_META_DATA)
        assertFalse(widget.exported)
        assertEquals(R.xml.app_widget_fox_route, widget.metaData.getInt(AppWidgetManager.META_DATA_APPWIDGET_PROVIDER))
        val fox = pm.getServiceInfo(ComponentName(context, FoxQuickSettingsTileService::class.java), 0)
        val last = pm.getServiceInfo(ComponentName(context, LastRouteQuickSettingsTileService::class.java), 0)
        assertEquals(R.drawable.ic_shortcut_fox, fox.icon)
        assertEquals(R.drawable.ic_shortcut_last_route, last.icon)
        assertNotEquals(fox.icon, last.icon)
        listOf(fox, last).forEach {
            assertTrue(it.exported)
            assertEquals("android.permission.BIND_QUICK_SETTINGS_TILE", it.permission)
            assertNotNull(it.loadIcon(pm))
        }
        assertFalse(pm.getActivityInfo(ComponentName(context, RouteShortcutActivity::class.java), 0).exported)
        val foxAction = RouteShortcutActivity.pendingIntent(context, RouteShortcutKind.Fox)
        val lastAction = RouteShortcutActivity.pendingIntent(context, RouteShortcutKind.LastSuccessful)
        assertNotEquals(foxAction, lastAction)
        if (android.os.Build.VERSION.SDK_INT >= 31) {
            assertTrue(foxAction.isImmutable)
            assertTrue(lastAction.isImmutable)
        }
    }

    @Test
    fun invalidActionAndDeletedLastRouteCannotScheduleOrChangeSelection() {
        val key = "dicode_shortcuts_last_successful_route"
        val previous = MmkvManager.decodeSettingsString(key)
        val selected = MmkvManager.getSelectServer()
        val version = LauncherManager.connectionRequestVersion()
        val deleted = "nonexistent-shortcut-fixture-route"
        assertNull(MmkvManager.decodeServerConfig(deleted))
        MmkvManager.encodeSettings(key, deleted)
        try {
            assertNull(RouteShortcutStore.resolve(context, RouteShortcutKind.LastSuccessful))
            val invalid = Intent(context, RouteShortcutActivity::class.java)
            val last = RouteShortcutActivity.intent(context, RouteShortcutKind.LastSuccessful)
            listOf(invalid, last).forEach { intent ->
                ActivityScenario.launch<RouteShortcutActivity>(intent).use { scenario ->
                    val deadline = android.os.SystemClock.elapsedRealtime() + 5_000
                    while (scenario.state != Lifecycle.State.DESTROYED && android.os.SystemClock.elapsedRealtime() < deadline)
                        Thread.sleep(25)
                    assertEquals(Lifecycle.State.DESTROYED, scenario.state)
                }
                assertEquals(version, LauncherManager.connectionRequestVersion())
                assertEquals(selected, MmkvManager.getSelectServer())
            }
        } finally {
            MmkvManager.encodeSettings(key, previous)
        }
    }

    @Test
    fun shortcutConsentUsesPlatformVpnPreparationWithoutGrantingIt() {
        check(SettingsManager.isVpnMode()) { "Run on fresh test app data in standard VPN mode" }
        val platform = VpnService.prepare(context)
        val shortcut = ShortcutVpnConsent.prepare(context)
        assertEquals(platform == null, shortcut == null)
        if (platform != null) {
            assertNotNull(shortcut)
            assertTrue(platform.filterEquals(shortcut))
        }
    }
}
