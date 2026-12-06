package com.v2ray.ang.service

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.ui.shortcuts.RouteShortcutActivity
import com.v2ray.ang.ui.shortcuts.RouteShortcutKind

/** These are launch actions, not connection indicators. Never start a VPN in the tile service. */
abstract class RouteShortcutTileService : TileService() {
    internal abstract val shortcut: RouteShortcutKind

    override fun attachBaseContext(newBase: Context?) {
        super.attachBaseContext(newBase?.let(AppLocaleManager::localizedContext))
    }

    override fun onStartListening() {
        super.onStartListening()
        qsTile?.apply {
            state = Tile.STATE_INACTIVE
            label = getString(shortcut.label)
            icon = Icon.createWithResource(this@RouteShortcutTileService, shortcut.icon)
            updateTile()
        }
    }

    override fun onClick() {
        super.onClick()
        if (isLocked) unlockAndRun(::openRouteActivity) else openRouteActivity()
    }

    private fun openRouteActivity() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
            startActivityAndCollapse(RouteShortcutActivity.pendingIntent(this, shortcut))
        else startLegacyRouteActivity(RouteShortcutActivity.intent(this, shortcut))
    }

    @Suppress("DEPRECATION")
    @SuppressLint("StartActivityAndCollapseDeprecated")
    private fun startLegacyRouteActivity(intent: Intent) {
        startActivityAndCollapse(intent)
    }
}

class FoxQuickSettingsTileService : RouteShortcutTileService() {
    internal override val shortcut = RouteShortcutKind.Fox
}

class LastRouteQuickSettingsTileService : RouteShortcutTileService() {
    internal override val shortcut = RouteShortcutKind.LastSuccessful
}
