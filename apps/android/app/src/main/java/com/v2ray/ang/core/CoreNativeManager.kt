package com.v2ray.ang.core

import android.content.Context
import com.v2ray.ang.AppConfig
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import go.Seq
import kotlinx.coroutines.CancellationException
import libv2ray.CoreCallbackHandler
import libv2ray.CoreController
import libv2ray.Libv2ray
import java.util.concurrent.atomic.AtomicBoolean

/**
 * V2Ray Native Library Manager
 *
 * Thread-safe singleton wrapper for Libv2ray native methods.
 * Provides initialization protection and unified API for V2Ray core operations.
 */
object CoreNativeManager {
    private val initialized = AtomicBoolean(false)
    private val exitProbeLeases = java.util.concurrent.ConcurrentLinkedQueue<AutoCloseable>()

    /**
     * Initialize V2Ray core environment.
     * This method is thread-safe and ensures initialization happens only once.
     * Subsequent calls will be ignored silently.
     *
     */
    fun initCoreEnv(context: Context?) {
        if (initialized.compareAndSet(false, true)) {
            try {
                Seq.setContext(context?.applicationContext)
                val assetPath = Utils.userAssetPath(context)
                val deviceId = Utils.getDeviceIdForXUDPBaseKey()
                Libv2ray.initCoreEnv(assetPath, deviceId)
                LogUtil.i(AppConfig.TAG, "V2Ray core environment initialized successfully")
            } catch (t: Throwable) {
                LogUtil.e(AppConfig.TAG, "Failed to initialize V2Ray core environment", t)
                initialized.set(false)
                throw t
            }
        } else {
            LogUtil.d(AppConfig.TAG, "V2Ray core environment already initialized, skipping")
        }
    }

    fun reconcileBrowserDialer(dialerAddr: String) {
        try {
            Libv2ray.reconcileBrowserDialer(dialerAddr)
            LogUtil.i(AppConfig.TAG, "Browser dialer reconciled successfully with address: $dialerAddr")
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            LogUtil.e(AppConfig.TAG, "Failed to reconcile browser dialer with address: $dialerAddr", t)
        }
    }


    /**
     * Get V2Ray core version.
     *
     * @return Version string of the V2Ray core
     */
    fun getLibVersion(): String {
        val raw = try {
            Libv2ray.checkVersionX()
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            runCatching { LogUtil.e(AppConfig.TAG, "Failed to check V2Ray version", t) }
            ""
        }
        return sanitizeLibVersion(raw)
    }

    internal fun sanitizeLibVersion(raw: String?): String {
        val trimmed = raw?.trim().orEmpty()
        if (trimmed.isBlank() || trimmed.equals("Unknown", ignoreCase = true)) {
            return com.v2ray.ang.BuildConfig.VERSION_NAME
        }
        val digits = Regex("\\d+").findAll(trimmed).mapNotNull { it.value.toIntOrNull() }.toList()
        return if (digits.isNotEmpty() && digits.any { it > 0 }) trimmed else com.v2ray.ang.BuildConfig.VERSION_NAME
    }

    /**
     * Measure outbound connection delay.
     *
     * @param config The configuration JSON string
     * @param testUrl The URL to test against
     * @param batch The batch of the measurement, which [cancelOutboundDelays] ends at once
     * @return Delay in milliseconds, or -1 if test failed or its batch was cancelled
     */
    fun measureOutboundDelay(config: String, testUrl: String): Long =
        measureOutboundDelay(config, testUrl, java.util.UUID.randomUUID().toString())

    fun measureOutboundDelay(config: String, testUrl: String, batch: String): Long {
        if (config.isBlank() || testUrl.isBlank()) return -1L
        return try {
            NativeProbeLifetime.shared { Libv2ray.measureOutboundDelayInBatch(batch, config, testUrl) }
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            runCatching { LogUtil.e(AppConfig.TAG, "Failed to measure outbound delay (${t.javaClass.simpleName}): ${t.message}") }
            -1L
        }
    }

    /**
     * End the measurements of a batch at once: the running ones return -1, and so do those that start later.
     *
     * @param batch The batch of the measurements
     */
    fun cancelOutboundDelays(batch: String) {
        try {
            Libv2ray.cancelOutboundDelays(batch)
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            runCatching { LogUtil.e(AppConfig.TAG, "Failed to cancel outbound delays", t) }
        }
    }

    /**
     * PattNG: opens the exit of this process's Xray and returns the port of its inbound: a mixed inbound
     * on the loopback address, which stays, with its routing rule, while the instance runs. Its exit-node
     * is the outbound tagged exit-node of [configuration], the JSON of an Xray configuration, and comes
     * with the outbounds it dials through; of the rest only the log counts, should the exit start the
     * instance. The Aether core of a scan, a key renewal or a latency test dials out through it, one at
     * a time. The exit is part of the instance that the process measures delays in, since a second
     * instance would take the dialer of the process from the measurements. Each successful call must be
     * followed by [closeExit].
     *
     * @throws Exception when the exit does not open, or another core holds it
     */
    fun openExit(context: Context, configuration: String): Int {
        initCoreEnv(context)
        val lease = NativeProbeLifetime.sharedLease()
        try {
            val port = Libv2ray.openExit(configuration).toInt()
            exitProbeLeases.add(lease)
            return port
        } catch (t: Throwable) { lease.close(); throw t }
    }

    /**
     * Close the exit [openExit] opened: its exit-node goes, with the outbounds it dials through.
     */
    fun closeExit() {
        try {
            Libv2ray.closeExit()
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            runCatching { LogUtil.e(AppConfig.TAG, "Failed to close the exit", t) }
        } finally { exitProbeLeases.poll()?.close() }
    }

    /**
     * Create a new core controller instance.
     *
     * @param handler The callback handler for core events
     * @return A new CoreController instance
     */
    fun newCoreController(handler: CoreCallbackHandler): CoreController {
        return try {
            Libv2ray.newCoreController(handler)
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "Failed to create core controller", e)
            throw e
        }
    }
}