package com.v2ray.ang.handler

import android.app.Notification
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.os.Build
import android.os.PowerManager
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.CoreServiceManager
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.extension.delay
import com.v2ray.ang.extension.toSpeedString
import com.v2ray.ang.extension.toTrafficString
import com.v2ray.ang.helper.NotificationHelper
import com.v2ray.ang.receiver.VpnNotificationActionReceiver
import com.v2ray.ang.ui.main.MainActivity
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.util.LogUtil
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlin.math.min

object NotificationManager {
    private const val NOTIFICATION_ID = 1
    private const val NOTIFICATION_PENDING_INTENT_CONTENT = 0
    private const val NOTIFICATION_PENDING_INTENT_STOP_V2RAY = 1
    private const val NOTIFICATION_PENDING_INTENT_RESTART_V2RAY = 2
    private const val NOTIFICATION_ICON_THRESHOLD = 3000
    private const val QUERY_INTERVAL_MS = TrafficTelemetryPolicy.QUERY_INTERVAL_MS

    private var lastQueryTime = 0L
    private var mBuilder: NotificationCompat.Builder? = null
    private var speedNotificationJob: Job? = null
    private var mNotificationManager: NotificationManager? = null
    @Volatile private var totalUplink = 0L
    @Volatile private var totalDownlink = 0L
    private val _trafficTotals = MutableStateFlow(0L to 0L)
    val trafficTotalsFlow = _trafficTotals.asStateFlow()

    fun trafficTotals(): Pair<Long, Long> = totalUplink to totalDownlink
    @Volatile private var lastPublishedTotals: Pair<Long, Long>? = null
    private var statusLine: String? = null
    private var lastContentText: String? = null

    /**
     * Shows a line above the traffic text while the running profile cannot carry traffic yet;
     * pass null once it can. The Aether warm-up uses it, since Xray is up before the tunnel
     * behind it is.
     */
    fun setStatusLine(text: String?) {
        statusLine = text
        val builder = mBuilder ?: return
        val content = composeContentText()
        builder.setStyle(NotificationCompat.BigTextStyle().bigText(content))
        builder.setContentText(content)
        getNotificationManager()?.notify(NOTIFICATION_ID, builder.build())
    }

    private fun composeContentText(): String? =
        listOfNotNull(statusLine, lastContentText?.takeIf { it.isNotEmpty() })
            .joinToString("\n")
            .ifEmpty { null }

    /**
     * Starts the speed notification.
     * @param currentConfig The current profile configuration.
     */
    fun startSpeedNotification() {
        if (speedNotificationJob?.isActive == true) return
        val service = getService() ?: return
        val power = service.getSystemService(PowerManager::class.java)
        // A service may start or reload while the display is already off, without receiving a
        // new ACTION_SCREEN_OFF. Never start the display-only sampler in that state.
        if (!TrafficTelemetryPolicy.shouldPoll(CoreServiceManager.isRunning(), power?.isInteractive)) return

        var lastZeroSpeed = false

        speedNotificationJob = CoroutineScope(Dispatchers.IO).launch {
            while (isActive) {
                lastZeroSpeed = try {
                    updateSpeedNotificationOnce(lastZeroSpeed)
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (_: Exception) {
                    // A transient stats query must not terminate the only live-traffic
                    // collector. Keep the job alive across core/network handovers.
                    LogUtil.w(AppConfig.TAG, "Traffic stats query failed; retrying")
                    lastZeroSpeed
                }
                delay(QUERY_INTERVAL_MS)
            }
        }
    }

    /**
     * Shows the notification.
     * @param currentConfig The current profile configuration.
     */
    fun showNotification(currentConfig: ProfileItem?) {
        val service = getService() ?: return

        // Reset last query time to avoid querying stats too soon after showing the notification
        lastQueryTime = SystemClock.elapsedRealtime() - QUERY_INTERVAL_MS
        totalUplink = 0L
        totalDownlink = 0L
        _trafficTotals.value = 0L to 0L
        lastPublishedTotals = null
        lastContentText = null

        val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT

        val startMainIntent = Intent(service, MainActivity::class.java)
        val contentPendingIntent = PendingIntent.getActivity(service, NOTIFICATION_PENDING_INTENT_CONTENT, startMainIntent, flags)

        val stopV2RayPendingIntent = VpnNotificationActionReceiver.pendingIntent(
            service, NOTIFICATION_PENDING_INTENT_STOP_V2RAY, requestVersion = null
        )
        val restartV2RayPendingIntent = VpnNotificationActionReceiver.pendingIntent(
            service, NOTIFICATION_PENDING_INTENT_RESTART_V2RAY, LauncherManager.connectionRequestVersion()
        )

        val channelId = createNotificationChannel()

        // AndroidX keeps the builder's Context; localized strings still come from the Service.
        mBuilder = NotificationCompat.Builder(service.applicationContext, channelId)
            .setSmallIcon(R.drawable.ic_dicode_notification)
            .setContentTitle(currentConfig?.remarks ?: service.getString(R.string.app_name))
            .setPriority(NotificationCompat.PRIORITY_LOW)
            .setOngoing(true)
            .setShowWhen(false)
            .setOnlyAlertOnce(true)
            .setContentIntent(contentPendingIntent)
            .addAction(
                R.drawable.ic_delete_24dp,
                service.getString(R.string.notification_action_stop_v2ray),
                stopV2RayPendingIntent
            )
            .addAction(
                R.drawable.ic_restore_24dp,
                service.getString(R.string.title_service_restart),
                restartV2RayPendingIntent
            )

        //mBuilder?.setDefaults(NotificationCompat.FLAG_ONLY_ALERT_ONCE)

        service.startForeground(NOTIFICATION_ID, mBuilder?.build())
    }

    /**
     * Fulfills or refreshes the foreground-service contract before a start command can
     * return early. A duplicate startForegroundService call still requires the service
     * to enter foreground state promptly, even when the core is already running.
     */
    fun ensureForeground() {
        val service = getService() ?: return
        val notification = mBuilder?.build()
        if (notification == null) showNotification(null) else service.startForeground(NOTIFICATION_ID, notification)
    }

    /**
     * Cancels the notification. Leaving the foreground removes the notification a service holds
     * there, but the proxy-only and the root service tear down in onDestroy, when stopSelf() has
     * already taken them out of the foreground: whatever was posted since is an ordinary
     * notification, and it is cancelled by its id.
     */
    fun cancelNotification() {
        val service = getService() ?: return
        speedNotificationJob?.cancel()
        speedNotificationJob = null
        service.stopForeground(Service.STOP_FOREGROUND_REMOVE)
        getNotificationManager()?.cancel(NOTIFICATION_ID)

        mBuilder = null
        statusLine = null
        lastContentText = null
        mNotificationManager = null
    }

    /**
     * Stops the speed notification.
     */
    fun stopSpeedNotification() {
        speedNotificationJob?.let {
            it.cancel()
            speedNotificationJob = null
            updateNotification("", 0, 0)
        }
    }

    /**
     * Creates the notification channel.
     * @return The channel ID.
     */
    private fun createNotificationChannel(): String {
        val channelId = AppConfig.RAY_NG_CHANNEL_ID
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return channelId
        val service = getService() ?: return channelId
        NotificationHelper.ensureNotificationChannel(
            context = service,
            channelId = channelId,
            channelNameRes = R.string.notification_channel_service,
            // Foreground-service notifications must remain visible; LOW is silent but valid.
            importance = NotificationManager.IMPORTANCE_LOW,
        ) {
            lightColor = Color.DKGRAY
            lockscreenVisibility = Notification.VISIBILITY_PRIVATE
        }
        return channelId
    }

    /**
     * Updates the notification with the given content text and traffic data.
     * @param contentText The content text.
     * @param proxyTraffic The proxy traffic.
     * @param directTraffic The direct traffic.
     */
    private fun updateNotification(contentText: String?, proxyTraffic: Long, directTraffic: Long) {
        // Taken once: the speed job runs on its own thread, and a stop clears the builder meanwhile.
        val builder = mBuilder ?: return
        if (proxyTraffic < NOTIFICATION_ICON_THRESHOLD && directTraffic < NOTIFICATION_ICON_THRESHOLD) {
            builder.setSmallIcon(R.drawable.ic_dicode_notification)
        } else if (proxyTraffic > directTraffic) {
            builder.setSmallIcon(R.drawable.ic_dicode_notification)
        } else {
            builder.setSmallIcon(R.drawable.ic_dicode_notification)
        }
        lastContentText = contentText
        val content = composeContentText()
        builder.setStyle(NotificationCompat.BigTextStyle().bigText(content))
        builder.setContentText(content)
        getNotificationManager()?.notify(NOTIFICATION_ID, builder.build())
    }

    /**
     * Gets the notification manager.
     * @return The notification manager.
     */
    private fun getNotificationManager(): NotificationManager? {
        if (mNotificationManager == null) {
            val service = getService() ?: return null
            mNotificationManager = service.applicationContext.getSystemService(Context.NOTIFICATION_SERVICE) as NotificationManager
        }
        return mNotificationManager
    }

    /**
     * Appends the speed string to the given text.
     * @param text The text to append to.
     * @param name The name of the tag.
     * @param up The uplink speed.
     * @param down The downlink speed.
     */
    private fun appendSpeedString(text: StringBuilder, name: String?, up: Double, down: Double) {
        var n = name ?: "no tag"
        n = n.take(min(n.length, 6))
        text.append(n)
        for (i in n.length..6 step 2) {
            text.append("\t")
        }
        text.append("\u2066•  ${up.toLong().toSpeedString()}↑  ${down.toLong().toSpeedString()}↓\u2069\n")
    }

    /**
     * Updates the speed notification once.
     * Queries traffic stats, separates proxy and direct, and updates the notification.
     * @param lastZeroSpeed The previous zero speed state.
     * @return The current zero speed state.
     */
    private fun updateSpeedNotificationOnce(lastZeroSpeed: Boolean): Boolean {
        val queryTime = SystemClock.elapsedRealtime()
        val sinceLastQueryIn = (queryTime - lastQueryTime)

        // If the query interval is too short, skip this round to avoid excessive CPU usage
        if (sinceLastQueryIn < QUERY_INTERVAL_MS) {
            LogUtil.w(AppConfig.TAG, "Query interval too short: ${sinceLastQueryIn}ms, skipping")
            return lastZeroSpeed
        }
        val sinceLastQueryInSeconds = sinceLastQueryIn / 1000.0

        var proxyUplink = 0L
        var proxyDownlink = 0L
        var directUplink = 0L
        var directDownlink = 0L

        CoreServiceManager.queryAllOutboundTrafficStats().forEach { stat ->
            when {
                // PattNG: the Aether core's tunnel, the traffic of the outbound that dials it a second time.
                stat.tag == AppConfig.TAG_EXIT_NODE -> Unit

                stat.tag == AppConfig.TAG_DIRECT -> {
                    when (stat.direction) {
                        AppConfig.UPLINK -> directUplink += stat.value
                        AppConfig.DOWNLINK -> directDownlink += stat.value
                    }
                }

                // Accumulate stats for all proxy outbounds (including custom subscription tags)
                stat.tag != AppConfig.TAG_BLOCKED -> {
                    when (stat.direction) {
                        AppConfig.UPLINK -> proxyUplink += stat.value
                        AppConfig.DOWNLINK -> proxyDownlink += stat.value
                    }
                }
            }
        }

        val proxyTotal = proxyUplink + proxyDownlink
        val directTotal = directUplink + directDownlink
        totalUplink += proxyUplink + directUplink
        totalDownlink += proxyDownlink + directDownlink
        _trafficTotals.value = totalUplink to totalDownlink
        // Unchanged totals need no repeated cross-process broadcast. A reopened UI gets the
        // current snapshot through its existing registration message, even when idle.
        publishTrafficSnapshot(force = false)
        TrafficStatsManager.record(
            CoreServiceManager.currentSessionGuid() ?: MmkvManager.getSelectServer(),
            proxyUplink + directUplink,
            proxyDownlink + directDownlink,
        )
        val zeroSpeed = proxyTotal + directTotal == 0L
        if (!zeroSpeed || !lastZeroSpeed) {
            val text = StringBuilder()
            appendSpeedString(
                text, AppConfig.TAG_PROXY,
                proxyUplink / sinceLastQueryInSeconds,
                proxyDownlink / sinceLastQueryInSeconds
            )
            appendSpeedString(
                text, AppConfig.TAG_DIRECT,
                directUplink / sinceLastQueryInSeconds,
                directDownlink / sinceLastQueryInSeconds
            )
            text.append("\u2066TOTAL  ↑ ${totalUplink.toTrafficString()}  •  ↓ ${totalDownlink.toTrafficString()}\u2069")
            updateNotification(text.toString(), proxyTotal, directTotal)
        }
        lastQueryTime = queryTime
        return zeroSpeed
    }

    /** Current counters for a newly registered/reopened UI; does not query the native core. */
    @Synchronized
    fun publishTrafficSnapshot(force: Boolean = true) {
        val current = _trafficTotals.value
        if (!force && !TrafficTelemetryPolicy.shouldPublish(lastPublishedTotals, current)) return
        val service = getService() ?: return
        MessageHelper.sendMsg2UI(service, AppConfig.MSG_TRAFFIC_STATS, "${current.first},${current.second}")
        lastPublishedTotals = current
    }

    /**
     * Gets the service instance.
     * @return The service instance.
     */
    private fun getService(): Service? {
        return CoreServiceManager.serviceControl?.get()?.getService()
    }
}
