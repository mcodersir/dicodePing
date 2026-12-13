package com.v2ray.ang.service

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.v2ray.ang.R
import com.v2ray.ang.ui.modules.ModulesActivity
import com.v2ray.ang.ui.settings.MockGpsController
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

/**
 * Foreground service (`foregroundServiceType="location"`) that keeps mock GPS updates
 * publishing every second even while Google Maps or another app is in the foreground.
 */
class MockGpsForegroundService : Service() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private var tickJob: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            MockGpsController.stop(applicationContext, stopService = false)
            stopForegroundAndSelf()
            return START_NOT_STICKY
        }

        val state = MockGpsController.state.value
        if (!state.enabled || state.point == null || !MockGpsController.isMockAppSelected(applicationContext)) {
            stopForegroundAndSelf()
            return START_NOT_STICKY
        }

        val notification = buildNotification(
            label = state.label,
            lat = state.point.latitude,
            lon = state.point.longitude,
        )
        val startedForeground = startAsLocationForeground(notification)
        if (!startedForeground) {
            stopForegroundAndSelf()
            return START_NOT_STICKY
        }

        startTickLoop()
        return START_STICKY
    }

    private fun startAsLocationForeground(notification: Notification): Boolean {
        ensureNotificationChannel()
        return try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                startForeground(
                    NOTIFICATION_ID,
                    notification,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_LOCATION,
                )
            } else {
                startForeground(NOTIFICATION_ID, notification)
            }
            true
        } catch (_: SecurityException) {
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                runCatching { startForeground(NOTIFICATION_ID, notification) }.isSuccess
            } else {
                false
            }
        } catch (_: RuntimeException) {
            false
        }
    }

    private fun startTickLoop() {
        tickJob?.cancel()
        tickJob = scope.launch {
            while (isActive) {
                val state = MockGpsController.state.value
                val point = state.point
                if (!state.enabled || point == null) {
                    stopForegroundAndSelf()
                    break
                }
                val result = MockGpsController.publishTickFromService(applicationContext, point)
                if (result == com.v2ray.ang.ui.settings.MockGpsSession.Result.SelectApp) {
                    stopForegroundAndSelf()
                    break
                }
                delay(1_000L)
            }
        }
    }

    private fun stopForegroundAndSelf() {
        tickJob?.cancel()
        tickJob = null
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            runCatching { stopForeground(STOP_FOREGROUND_REMOVE) }
        } else {
            @Suppress("DEPRECATION")
            runCatching { stopForeground(true) }
        }
        stopSelf()
    }

    private fun ensureNotificationChannel() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        val manager = getSystemService(NotificationManager::class.java) ?: return
        if (manager.getNotificationChannel(CHANNEL_ID) != null) return
        val channel = NotificationChannel(
            CHANNEL_ID,
            getString(R.string.dicode_mock_gps_title),
            NotificationManager.IMPORTANCE_LOW,
        ).apply {
            setShowBadge(false)
        }
        manager.createNotificationChannel(channel)
    }

    private fun buildNotification(label: String, lat: Double, lon: Double): Notification {
        val openIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, ModulesActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val stopIntent = PendingIntent.getService(
            this,
            1,
            Intent(this, MockGpsForegroundService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val coords = String.format(java.util.Locale.US, "%.5f, %.5f", lat, lon)
        val content = if (label.isNotBlank()) "$label ($coords)" else coords
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_module_location_24dp)
            .setContentTitle(getString(R.string.dicode_mock_gps_title))
            .setContentText(content)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .setContentIntent(openIntent)
            .addAction(0, getString(R.string.dicode_mock_gps_stop), stopIntent)
            .build()
    }

    override fun onDestroy() {
        tickJob?.cancel()
        scope.cancel()
        super.onDestroy()
    }

    companion object {
        private const val CHANNEL_ID = "dicode_mock_gps"
        private const val NOTIFICATION_ID = 51920
        const val ACTION_START = "com.v2ray.ang.action.MOCK_GPS_START"
        const val ACTION_STOP = "com.v2ray.ang.action.MOCK_GPS_STOP"

        fun start(context: Context): Boolean = runCatching {
            val intent = Intent(context, MockGpsForegroundService::class.java).setAction(ACTION_START)
            ContextCompat.startForegroundService(context, intent)
            true
        }.getOrDefault(false)

        fun stop(context: Context) {
            runCatching {
                context.stopService(Intent(context, MockGpsForegroundService::class.java))
            }
        }
    }
}
