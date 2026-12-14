package com.v2ray.ang.service

import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import com.v2ray.ang.AppConfig
import com.v2ray.ang.extension.delay
import com.v2ray.ang.util.LogUtil
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * Watches the network that carries the tunnel and reports topology changes.
 *
 * Cellular -> Wi-Fi is a make-before-break handover: the new network is announced while the old one
 * is still connected, so the socket to the server is never reset and the core keeps using a dead
 * connection. Deciding that a handover happened is what this class is for, acting on it is not.
 *
 * Only used from Android P and above, see CoreServiceManager.startNetworkMonitor().
 * [onHandover] is invoked on a background thread after the debounce window and may block.
 */
class NetworkMonitor(
    private val connectivity: ConnectivityManager,
    private val onUnderlyingNetworksChanged: (Array<Network>?) -> Unit,
    private val onHandover: () -> Unit,
    private val requestFactory: () -> NetworkRequest = {
        NetworkRequest.Builder()
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_RESTRICTED)
            .build()
    },
    private val lostDebounceMs: Long = LOST_DEBOUNCE_MS,
) {
    private companion object {
        const val HANDOVER_DEBOUNCE_MS = 1000L
        const val LOST_DEBOUNCE_MS = 2500L

        private val TRACKED_TRANSPORTS = intArrayOf(
            NetworkCapabilities.TRANSPORT_CELLULAR,
            NetworkCapabilities.TRANSPORT_WIFI,
            NetworkCapabilities.TRANSPORT_BLUETOOTH,
            NetworkCapabilities.TRANSPORT_ETHERNET,
            NetworkCapabilities.TRANSPORT_VPN,
            NetworkCapabilities.TRANSPORT_WIFI_AWARE,
            NetworkCapabilities.TRANSPORT_LOWPAN,
            NetworkCapabilities.TRANSPORT_USB,
        )

        fun transportsMask(capabilities: NetworkCapabilities?): Int {
            if (capabilities == null) return 0
            var mask = 0
            for (transport in TRACKED_TRANSPORTS) {
                if (capabilities.hasTransport(transport)) {
                    mask = mask or (1 shl transport)
                }
            }
            return mask
        }

        fun isValidated(capabilities: NetworkCapabilities?): Boolean =
            capabilities?.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED) == true
    }

    internal data class UpstreamSignature<out N>(
        val network: N,
        val validated: Boolean,
        val transportsMask: Int,
    )

    internal data class AvailableOutcome(
        val dispatchUnderlying: Boolean,
        val triggerHandover: Boolean,
    )

    internal class UpstreamTracker<N : Any> {
        private var upstream: N? = null
        private var lostPendingNetwork: N? = null
        private var hadUpstream = false
        private var lastDispatched: UpstreamSignature<N>? = null

        @Synchronized
        fun currentUpstream(): N? = upstream

        @Synchronized
        fun onAvailable(network: N, validated: Boolean, transportsMask: Int): AvailableOutcome {
            val previousEffective = upstream ?: lostPendingNetwork
            upstream = network
            lostPendingNetwork = null
            val sig = UpstreamSignature(network, validated, transportsMask)
            val dispatchUnderlying = sig != lastDispatched
            if (dispatchUnderlying) lastDispatched = sig
            val triggerHandover = hadUpstream && previousEffective != null && previousEffective != network
            hadUpstream = true
            return AvailableOutcome(dispatchUnderlying, triggerHandover)
        }

        @Synchronized
        fun onCapabilitiesChanged(network: N, validated: Boolean, transportsMask: Int): Boolean {
            if (network != upstream) return false
            val sig = UpstreamSignature(network, validated, transportsMask)
            if (sig == lastDispatched) return false
            lastDispatched = sig
            return true
        }

        @Synchronized
        fun onLost(network: N): Boolean {
            if (network != upstream) return false
            lostPendingNetwork = network
            upstream = null
            return true
        }

        @Synchronized
        fun onLostGraceExpired(network: N): Boolean {
            if (upstream != null || lostPendingNetwork != network) return false
            lostPendingNetwork = null
            lastDispatched = null
            return true
        }

        @Synchronized
        fun reset() {
            upstream = null
            lostPendingNetwork = null
            hadUpstream = false
            lastDispatched = null
        }
    }

    private val tracker = UpstreamTracker<Network>()
    private var handoverJob: Job? = null
    private var lostGraceJob: Job? = null
    private var registered = false

    /**
     * Unfortunately registerDefaultNetworkCallback is going to return our VPN interface:
     * https://android.googlesource.com/platform/frameworks/base/+/dda156ab0c5d66ad82bdcf76cda07cbc0a9c8a2e
     *
     * This makes doing a requestNetwork with REQUEST necessary so that we don't get ALL possible networks that
     * satisfies default network capabilities but only THE default network. Unfortunately we need to have
     * android.permission.CHANGE_NETWORK_STATE to be able to call requestNetwork.
     *
     * Source: https://android.googlesource.com/platform/frameworks/base/+/2df4c7d/services/core/java/com/android/server/ConnectivityService.java#887
     */
    private val request by lazy(requestFactory)

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onAvailable(network: Network) {
            lostGraceJob?.cancel()
            lostGraceJob = null
            val caps = runCatching { connectivity.getNetworkCapabilities(network) }.getOrNull()
            if (caps != null && !caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)) return
            val outcome = tracker.onAvailable(network, isValidated(caps), transportsMask(caps))
            if (outcome.dispatchUnderlying) {
                onUnderlyingNetworksChanged(arrayOf(network))
            }
            if (outcome.triggerHandover) {
                scheduleHandover(network)
            }
        }

        override fun onCapabilitiesChanged(network: Network, networkCapabilities: NetworkCapabilities) {
            if (!networkCapabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)) return
            if (tracker.onCapabilitiesChanged(network, isValidated(networkCapabilities), transportsMask(networkCapabilities))) {
                onUnderlyingNetworksChanged(arrayOf(network))
            }
        }

        override fun onLost(network: Network) {
            if (!tracker.onLost(network)) return
            handoverJob?.cancel()
            handoverJob = null
            lostGraceJob?.cancel()
            lostGraceJob = null
            if (lostDebounceMs <= 0L) {
                if (registered && tracker.onLostGraceExpired(network)) {
                    onUnderlyingNetworksChanged(null)
                }
                return
            }
            lostGraceJob = CoroutineScope(Dispatchers.IO).launch {
                try {
                    delay(lostDebounceMs)
                    if (registered && tracker.onLostGraceExpired(network)) {
                        onUnderlyingNetworksChanged(null)
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    LogUtil.e(AppConfig.TAG, "NetworkMonitor: Failed to handle lost network", e)
                }
            }
        }
    }

    /**
     * Starts watching. Safe to call more than once, only the first call registers.
     */
    fun register() {
        if (registered) return
        try {
            connectivity.requestNetwork(request, callback)
            registered = true
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "NetworkMonitor: Failed to request network", e)
        }
    }

    /**
     * Stops watching and drops the tracked state. Safe to call more than once.
     */
    fun unregister() {
        handoverJob?.cancel()
        handoverJob = null
        lostGraceJob?.cancel()
        lostGraceJob = null
        tracker.reset()
        if (!registered) return
        registered = false
        try {
            connectivity.unregisterNetworkCallback(callback)
        } catch (e: Exception) {
            LogUtil.w(AppConfig.TAG, "NetworkMonitor: Failed to unregister callback", e)
        }
    }

    private fun scheduleHandover(network: Network) {
        LogUtil.i(AppConfig.TAG, "NetworkMonitor: Upstream is now $network")
        handoverJob?.cancel()
        handoverJob = CoroutineScope(Dispatchers.IO).launch {
            try {
                delay(HANDOVER_DEBOUNCE_MS)
                if (tracker.currentUpstream() == network && registered) onHandover()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "NetworkMonitor: Failed to handle upstream change", e)
            }
        }
    }
}
