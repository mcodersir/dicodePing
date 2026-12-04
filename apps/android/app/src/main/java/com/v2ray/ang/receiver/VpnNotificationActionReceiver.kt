package com.v2ray.ang.receiver

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import com.v2ray.ang.AppConfig
import com.v2ray.ang.helper.MessageHelper

/** Explicit private endpoint for VPN notification actions; in-app daemon IPC stays unchanged. */
class VpnNotificationActionReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        when (intent.action) {
            ACTION_STOP -> MessageHelper.sendMsg2Service(context, AppConfig.MSG_STATE_STOP, "")
            ACTION_RESTART -> intent.getStringExtra(EXTRA_REQUEST_VERSION)?.let {
                MessageHelper.sendMsg2Service(context, AppConfig.MSG_STATE_RESTART, it)
            }
        }
    }

    companion object {
        private const val ACTION_STOP = "${AppConfig.ANG_PACKAGE}.action.notification.stop"
        private const val ACTION_RESTART = "${AppConfig.ANG_PACKAGE}.action.notification.restart"
        private const val EXTRA_REQUEST_VERSION = "requestVersion"

        internal fun actionIntent(context: Context, requestVersion: String?): Intent =
            Intent(context, VpnNotificationActionReceiver::class.java).apply {
                action = if (requestVersion == null) ACTION_STOP else ACTION_RESTART
                if (requestVersion != null) putExtra(EXTRA_REQUEST_VERSION, requestVersion)
            }

        internal fun pendingIntent(context: Context, requestCode: Int, requestVersion: String?): PendingIntent =
            PendingIntent.getBroadcast(
                context,
                requestCode,
                actionIntent(context, requestVersion),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
    }
}
