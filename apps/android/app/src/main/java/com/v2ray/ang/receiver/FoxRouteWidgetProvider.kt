package com.v2ray.ang.receiver

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.widget.RemoteViews
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.CoreServiceManager
import com.v2ray.ang.ui.shortcuts.FoxShortcutToggle
import com.v2ray.ang.ui.shortcuts.FoxToggleOutcome
import com.v2ray.ang.ui.shortcuts.RouteShortcutActivity
import com.v2ray.ang.ui.shortcuts.RouteShortcutKind
import com.v2ray.ang.ui.shortcuts.RouteShortcutStore
import com.v2ray.ang.ui.shortcuts.ShortcutVpnConsent

class FoxRouteWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, appWidgetManager: AppWidgetManager, appWidgetIds: IntArray) {
        super.onUpdate(context, appWidgetManager, appWidgetIds)
        val running = FoxShortcutToggle.isFoxRouteRunning(context)
        val needsConsent = !running && needsVpnConsentWithRoute(context)
        updateWidgetState(context, appWidgetManager, appWidgetIds, running, needsConsent)
    }

    private fun needsVpnConsentWithRoute(context: Context): Boolean =
        runCatching {
            RouteShortcutStore.resolve(context, RouteShortcutKind.Fox) != null &&
                ShortcutVpnConsent.prepare(context) != null
        }.getOrDefault(false)

    private fun updateAllWidgets(context: Context, isRunning: Boolean, needsConsent: Boolean = false) {
        val manager = AppWidgetManager.getInstance(context) ?: return
        val ids = manager.getAppWidgetIds(ComponentName(context, FoxRouteWidgetProvider::class.java))
        if (ids.isEmpty()) return
        updateWidgetState(context, manager, ids, isRunning, needsConsent)
    }

    private fun updateWidgetState(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray,
        isRunning: Boolean,
        needsConsent: Boolean,
    ) {
        val remoteViews = RemoteViews(context.packageName, R.layout.widget_fox_route)
        // Never start activities from a BroadcastReceiver (Android 10+ BAL block).
        // When VPN consent is missing, bind a direct interactive PendingIntent.getActivity().
        val clickPendingIntent = if (!isRunning && needsConsent) {
            RouteShortcutActivity.pendingIntent(context, RouteShortcutKind.Fox)
        } else {
            val clickIntent = Intent(context, FoxRouteWidgetProvider::class.java).apply {
                action = ACTION_FOX_WIDGET_CLICK
            }
            PendingIntent.getBroadcast(
                context,
                R.id.fox_route_widget_button,
                clickIntent,
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
        }
        remoteViews.setOnClickPendingIntent(R.id.fox_route_widget_button, clickPendingIntent)

        if (isRunning) {
            remoteViews.setInt(R.id.fox_route_widget_button, "setBackgroundResource", R.drawable.ic_rounded_corner_fox_active)
            remoteViews.setTextColor(R.id.fox_route_widget_button, ACTIVE_TEXT_COLOR)
            remoteViews.setTextViewText(
                R.id.fox_route_widget_button,
                CoreServiceManager.getRunningServerName().ifBlank { context.getString(R.string.dicode_shortcut_fox) },
            )
        } else {
            remoteViews.setInt(R.id.fox_route_widget_button, "setBackgroundResource", R.drawable.ic_rounded_corner_inactive)
            remoteViews.setTextColor(R.id.fox_route_widget_button, INACTIVE_TEXT_COLOR)
            remoteViews.setTextViewText(
                R.id.fox_route_widget_button,
                context.getString(if (needsConsent) R.string.dicode_shortcut_permission_short else R.string.dicode_shortcut_fox),
            )
        }
        remoteViews.setTextViewCompoundDrawablesRelative(
            R.id.fox_route_widget_button,
            R.drawable.ic_shortcut_fox,
            0,
            0,
            0,
        )

        for (appWidgetId in appWidgetIds) {
            appWidgetManager.updateAppWidget(appWidgetId, remoteViews)
        }
    }

    private fun postVpnConsentNotification(context: Context) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            return
        }
        val nm = context.getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager ?: return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            val channel = NotificationChannel(
                CONSENT_CHANNEL_ID,
                context.getString(R.string.dicode_shortcut_fox),
                NotificationManager.IMPORTANCE_HIGH,
            )
            nm.createNotificationChannel(channel)
        }
        val consentPendingIntent = RouteShortcutActivity.pendingIntent(context, RouteShortcutKind.Fox)
        val notification = NotificationCompat.Builder(context.applicationContext, CONSENT_CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_shortcut_fox)
            .setContentTitle(context.getString(R.string.dicode_shortcut_fox))
            .setContentText(context.getString(R.string.dicode_shortcut_permission))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setAutoCancel(true)
            .setContentIntent(consentPendingIntent)
            .build()
        runCatching { nm.notify(CONSENT_NOTIFICATION_ID, notification) }
    }

    private fun cancelVpnConsentNotification(context: Context) {
        val nm = context.getSystemService(Context.NOTIFICATION_SERVICE) as? NotificationManager ?: return
        runCatching { nm.cancel(CONSENT_NOTIFICATION_ID) }
    }

    override fun onReceive(context: Context, intent: Intent) {
        super.onReceive(context, intent)
        when (intent.action) {
            ACTION_FOX_WIDGET_CLICK,
            AppConfig.BROADCAST_ACTION_WIDGET_CLICK -> {
                when (FoxShortcutToggle.toggle(context) { postVpnConsentNotification(context) }) {
                    FoxToggleOutcome.STARTED -> {
                        cancelVpnConsentNotification(context)
                        updateAllWidgets(context, isRunning = true, needsConsent = false)
                    }
                    FoxToggleOutcome.STOPPED -> {
                        updateAllWidgets(context, isRunning = false, needsConsent = false)
                    }
                    FoxToggleOutcome.NEEDS_VPN_CONSENT -> {
                        updateAllWidgets(context, isRunning = false, needsConsent = true)
                    }
                    FoxToggleOutcome.NO_FOX_ROUTE -> {
                        updateAllWidgets(context, isRunning = false, needsConsent = false)
                    }
                }
            }

            AppConfig.BROADCAST_ACTION_ACTIVITY -> {
                val manager = AppWidgetManager.getInstance(context) ?: return
                val ids = manager.getAppWidgetIds(ComponentName(context, FoxRouteWidgetProvider::class.java))
                if (ids.isEmpty()) return
                when (intent.getIntExtra("key", 0)) {
                    AppConfig.MSG_STATE_RUNNING,
                    AppConfig.MSG_STATE_START_SUCCESS -> {
                        val running = FoxShortcutToggle.isFoxRouteRunning(context)
                        if (running) cancelVpnConsentNotification(context)
                        updateWidgetState(context, manager, ids, running, needsConsent = false)
                    }

                    AppConfig.MSG_STATE_NOT_RUNNING,
                    AppConfig.MSG_STATE_START_FAILURE,
                    AppConfig.MSG_STATE_STOP,
                    AppConfig.MSG_STATE_STOP_SUCCESS -> {
                        updateWidgetState(context, manager, ids, isRunning = false, needsConsent = needsVpnConsentWithRoute(context))
                    }
                }
            }
        }
    }

    companion object {
        const val ACTION_FOX_WIDGET_CLICK = "${AppConfig.ANG_PACKAGE}.action.fox_widget.click"
        private const val CONSENT_CHANNEL_ID = "fox_widget_vpn_consent"
        private const val CONSENT_NOTIFICATION_ID = 7101
        private const val ACTIVE_TEXT_COLOR = 0xFFFFFFFF.toInt()
        private const val INACTIVE_TEXT_COLOR = 0xFFE5E7EB.toInt()
    }
}
