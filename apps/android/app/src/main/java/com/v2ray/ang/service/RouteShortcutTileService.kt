package com.v2ray.ang.service

import android.annotation.SuppressLint
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.graphics.drawable.Icon
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import androidx.core.content.ContextCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.CoreServiceManager
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.ui.shortcuts.FoxShortcutToggle
import com.v2ray.ang.ui.shortcuts.FoxToggleOutcome
import com.v2ray.ang.ui.shortcuts.RouteShortcutActivity
import com.v2ray.ang.ui.shortcuts.RouteShortcutKind
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import java.lang.ref.SoftReference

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

    protected fun openRouteActivity() {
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

    private var mMsgReceive: BroadcastReceiver? = null

    fun setState(state: Int) {
        val tile = qsTile ?: return
        tile.icon = Icon.createWithResource(applicationContext, shortcut.icon)
        if (state == Tile.STATE_ACTIVE) {
            tile.state = Tile.STATE_ACTIVE
            tile.label = CoreServiceManager.getRunningServerName().ifBlank { getString(shortcut.label) }
        } else {
            tile.state = Tile.STATE_INACTIVE
            tile.label = getString(shortcut.label)
        }
        tile.updateTile()
    }

    override fun onStartListening() {
        // Skip RouteShortcutTileService.onStartListening which forces STATE_INACTIVE.
        if (FoxShortcutToggle.isFoxRouteRunning(this)) {
            setState(Tile.STATE_ACTIVE)
        } else {
            setState(Tile.STATE_INACTIVE)
        }
        mMsgReceive = ReceiveMessageHandler(this)
        val mFilter = IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY)
        ContextCompat.registerReceiver(applicationContext, mMsgReceive, mFilter, Utils.receiverFlags())
        MessageHelper.sendMsg2Service(this, AppConfig.MSG_REGISTER_CLIENT, "")
    }

    override fun onStopListening() {
        super.onStopListening()
        try {
            mMsgReceive?.let { applicationContext.unregisterReceiver(it) }
            mMsgReceive = null
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "Failed to unregister receiver", e)
        }
    }

    override fun onClick() {
        when (FoxShortcutToggle.toggle(this) {
            if (isLocked) unlockAndRun(::openRouteActivity) else openRouteActivity()
        }) {
            FoxToggleOutcome.STARTED -> setState(Tile.STATE_ACTIVE)
            FoxToggleOutcome.STOPPED, FoxToggleOutcome.NO_FOX_ROUTE -> setState(Tile.STATE_INACTIVE)
            FoxToggleOutcome.NEEDS_VPN_CONSENT -> Unit
        }
    }

    private class ReceiveMessageHandler(context: FoxQuickSettingsTileService) : BroadcastReceiver() {
        private val mReference: SoftReference<FoxQuickSettingsTileService> = SoftReference(context)

        override fun onReceive(ctx: Context?, intent: Intent?) {
            val context = mReference.get() ?: return
            when (intent?.getIntExtra("key", 0)) {
                AppConfig.MSG_STATE_RUNNING,
                AppConfig.MSG_STATE_START_SUCCESS -> {
                    context.setState(
                        if (FoxShortcutToggle.isFoxRouteRunning(context)) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
                    )
                }

                AppConfig.MSG_STATE_NOT_RUNNING,
                AppConfig.MSG_STATE_START_FAILURE,
                AppConfig.MSG_STATE_STOP_SUCCESS -> {
                    context.setState(Tile.STATE_INACTIVE)
                }
            }
        }
    }
}

class LastRouteQuickSettingsTileService : RouteShortcutTileService() {
    internal override val shortcut = RouteShortcutKind.LastSuccessful
}
