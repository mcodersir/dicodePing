package com.v2ray.ang.service

import android.annotation.SuppressLint
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Network
import android.net.ProxyInfo
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.os.StrictMode
import com.v2ray.ang.AppConfig
import com.v2ray.ang.AppConfig.LOOPBACK
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.R
import com.v2ray.ang.contracts.ServiceControl
import com.v2ray.ang.contracts.Tun2SocksControl
import com.v2ray.ang.core.CoreServiceManager
import com.v2ray.ang.core.FoxWarpPreVpnGate
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.NotificationManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.root.RootLanSharing
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import java.lang.ref.SoftReference
import java.util.concurrent.atomic.AtomicBoolean

@SuppressLint("VpnServicePolicy")
class CoreVpnService : VpnService(), ServiceControl {
    private lateinit var mInterface: ParcelFileDescriptor
    private var isRunning = false
    private var tun2SocksService: Tun2SocksControl? = null
    private val isStartingLock = AtomicBoolean(false)
    private val lifecycleWorker = CoreLifecycleWorker.executor
    private val stopRequested = AtomicBoolean(false)
    private val tornDown = AtomicBoolean(false)
    private var foxWarpVpnLease: FoxWarpPreVpnGate.Lease? = null

    override fun onCreate() {
        super.onCreate()
        LogUtil.i(AppConfig.TAG, "StartCore-VPN: Service created")
        val policy = StrictMode.ThreadPolicy.Builder().permitAll().build()
        StrictMode.setThreadPolicy(policy)
        CoreServiceManager.serviceControl = SoftReference(this)
    }

    override fun onRevoke() {
        com.v2ray.ang.core.LauncherManager.cancelPendingConnectionRequests()
        LogUtil.w(AppConfig.TAG, "StartCore-VPN: Permission revoked")
        stopService()
    }

//    override fun onLowMemory() {
//        stopV2Ray()
//        super.onLowMemory()
//    }

    override fun onDestroy() {
        super.onDestroy()
        LogUtil.i(AppConfig.TAG, "StartCore-VPN: Service destroyed")

        stopRequested.set(true)
        CoreServiceManager.cancelFoxStartup(this)
        lifecycleWorker.execute {
            stopAllService(isForced = false)
            CoreServiceManager.serviceDestroyed(this)
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        NotificationManager.ensureForeground()
        if (!com.v2ray.ang.core.LauncherManager.isCurrentStartRequest(intent)) {
            if (CoreServiceManager.isServiceRunning()) return START_STICKY
            stopSelf(startId)
            return START_NOT_STICKY
        }
        if (stopRequested.get() || tornDown.get()) {
            CoreServiceManager.deferStartUntilDestroyed(this, com.v2ray.ang.core.LauncherManager.startRequestVersion(intent))
            return START_NOT_STICKY
        }
        // A new service instance has a new lock. Clearing it on a duplicate OS
        // start would allow a second startup to replace the first one's TUN.
        val isSystemVpnStart = intent == null || intent.action == SERVICE_INTERFACE
        if (CoreServiceManager.isServiceRunning()) return START_STICKY
        if (!tryLockStart()) {
            LogUtil.w(AppConfig.TAG, "StartCore-VPN: Start already in progress")
            return START_NOT_STICKY
        }
        LogUtil.i(AppConfig.TAG, "StartCore-VPN: Service command received, systemVpnStart=$isSystemVpnStart")
        stopRequested.set(false)
        lifecycleWorker.execute {
            try {
                if (stopRequested.get() || !com.v2ray.ang.core.LauncherManager.isCurrentStartRequest(intent)) return@execute
                NotificationManager.ensureForeground()
                if (FoxWarpPreVpnGate.requiresVpnLease(this) && foxWarpVpnLease == null) {
                    foxWarpVpnLease = FoxWarpPreVpnGate.tryAcquire(this)
                        ?: throw IllegalStateException(getString(R.string.fox_auto_warp_preparing))
                }
                if (!setupVpnService()) {
                    stopRequested.set(true)
                    stopAllService()
                    return@execute
                }
                if (stopRequested.get() || !com.v2ray.ang.core.LauncherManager.isCurrentStartRequest(intent)) {
                    stopAllService()
                    return@execute
                }
                startService()
                if (stopRequested.get()) stopAllService()
            } catch (error: Exception) {
                LogUtil.e(AppConfig.TAG, "StartCore-VPN: Startup failed (${error.javaClass.simpleName})")
                MessageHelper.sendMsg2UI(this, AppConfig.MSG_STATE_START_FAILURE, error.message.orEmpty())
                stopAllService()
            } finally { unlockStart() }
        }
        return START_NOT_STICKY
    }

    override fun getService(): Service {
        return this
    }

    override fun startService() {
        if (!::mInterface.isInitialized) {
            LogUtil.e(AppConfig.TAG, "StartCore-VPN: Interface not initialized")
            return
        }
        if (!CoreServiceManager.startCoreLoop(mInterface, this)) {
            LogUtil.e(AppConfig.TAG, "StartCore-VPN: Failed to start core loop")
            stopAllService()
            return
        }
        // tun2socks sets itself up on its own thread while Xray starts and ends without a word when
        // that fails. This one look, at the end of the start, is what tells; nothing looks again.
        if (!Tun2SocksControl.startMayGoOn(tun2SocksService) { it.isTun2SocksRunning() }) {
            failTun2Socks("gave up while setting itself up")
            return
        }

        // Start LAN sharing if enabled in settings
        RootLanSharing.startClientSharing(this)
    }

    override fun stopService() {
        stopRequested.set(true)
        CoreServiceManager.cancelFoxStartup(this)
        if (!lifecycleWorker.isShutdown) lifecycleWorker.execute { stopAllService(true) }
    }

    override fun vpnProtect(socket: Int): Boolean {
        return protect(socket)
    }

    @Volatile
    private var lastUnderlyingNetworks: List<Network>? = null

    override fun setUnderlyingNetworks(networks: Array<Network>?): Boolean {
        val next = networks?.toList()
        if (next == lastUnderlyingNetworks) return true
        lastUnderlyingNetworks = next
        return super<VpnService>.setUnderlyingNetworks(networks)
    }

    override fun attachBaseContext(newBase: Context?) {
        val context = newBase?.let(AppLocaleManager::localizedContext)
        super.attachBaseContext(context)
    }

    /**
     * Sets up the VPN service.
     * Prepares the VPN and configures it if preparation is successful.
     */
    private fun setupVpnService(): Boolean {
        val prepare = prepare(this)
        if (prepare != null) {
            LogUtil.e(AppConfig.TAG, "StartCore-VPN: Permission not granted")
            return false
        }

        if (configureVpnService() != true) {
            LogUtil.e(AppConfig.TAG, "StartCore-VPN: Configuration failed")
            return false
        }

        if (!runTun2socks()) {
            failTun2Socks("could not be started")
            return false
        }
        return true
    }

    /**
     * Ends a start whose tun2socks is not there. The interface is up by then and takes every packet
     * of the device, so a start that went on would leave Xray, the Aether core and the main screen
     * connected over a tunnel nothing reads.
     */
    private fun failTun2Socks(what: String) {
        LogUtil.e(AppConfig.TAG, "StartCore-VPN: tun2socks $what, stopping the service")
        MessageHelper.sendMsg2UI(this, AppConfig.MSG_STATE_START_FAILURE, "")
        stopAllService()
    }

    /**
     * Configures the VPN service.
     * @return True if the VPN service was configured successfully, false otherwise.
     */
    private fun configureVpnService(): Boolean {
        // PattNG: the builder's set-up from the settings sits in the try too, so that a setting the builder refuses, or
        // one that cannot be read, ends the start like a failed establish rather than escaping onStartCommand and
        // ending the process.
        try {
            val ipv6 = MmkvManager.decodeSettingsBool(AppConfig.PREF_IPV6_ENABLED, AppConfig.DEFAULT_IPV6_ENABLED)
            val builder = Builder()

            // Configure network settings (addresses, routing and DNS)
            configureNetworkSettings(builder, ipv6)

            // Configure app-specific settings (session name and per-app proxy)
            configurePerAppProxy(builder)

            // Close the old interface since the parameters have been changed
            try {
                if (::mInterface.isInitialized) {
                    mInterface.close()
                }
            } catch (e: Exception) {
                LogUtil.w(AppConfig.TAG, "StartCore-VPN: closing the old VPN interface failed (${e.javaClass.simpleName})")
            }

            // Configure platform-specific features
            configurePlatformFeatures(builder)

            // Create a new interface using the builder and save the parameters
            mInterface = establishFallingBackToIpv4(ipv6, { builder.establish()!! }, ::establishWithoutIpv6) { e ->
                LogUtil.w(AppConfig.TAG, "StartCore-VPN: IPv6 establish failed (${e.javaClass.simpleName}), retrying with IPv4")
            }
            isRunning = true
            return true
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "StartCore-VPN: setting up the VPN interface failed (${e.javaClass.simpleName})")
            stopAllService()
        }
        return false
    }

    /**
     * The VPN interface once more, without IPv6, for a kernel that refuses it ([establishFallingBackToIpv4]).
     */
    private fun establishWithoutIpv6(): ParcelFileDescriptor {
        val builder = Builder()
        configureNetworkSettings(builder, ipv6 = false)
        configurePerAppProxy(builder)
        configurePlatformFeatures(builder)
        return builder.establish()!!
    }

    /**
     * Configures the basic network settings for the VPN.
     * This includes IP addresses, routing rules, and DNS servers.
     *
     * @param builder The VPN Builder to configure
     * @param ipv6 Whether the interface takes the IPv6 address, routes and DNS servers ([addVpnDnsServers])
     */
    private fun configureNetworkSettings(builder: Builder, ipv6: Boolean) {
        // Pick the carrier before establishing the replacement VPN. The old
        // default network can still be another VPN while Android tears it down.
        val connectivity = getSystemService(android.net.ConnectivityManager::class.java)
        // The default network can still be the old VPN. A callback is asynchronous and cannot
        // supply the carrier snapshot needed before establish(); retain the synchronous API here.
        val networks = connectivity.allNetworks
        val carrier = networks.mapNotNull { network ->
            connectivity.getNetworkCapabilities(network)?.let { caps -> network to caps }
        }.filter { (_, caps) -> caps.hasCapability(android.net.NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
            && caps.hasCapability(android.net.NetworkCapabilities.NET_CAPABILITY_INTERNET) }
            .maxByOrNull { (_, caps) -> if (caps.hasCapability(android.net.NetworkCapabilities.NET_CAPABILITY_VALIDATED)) 1 else 0 }?.first
        if (carrier != null) builder.setUnderlyingNetworks(arrayOf(carrier))
        val vpnConfig = SettingsManager.getCurrentVpnInterfaceAddressConfig()
        val bypassLan = SettingsManager.routingRulesetsBypassLan() ||
            MmkvManager.decodeSettingsBool(com.v2ray.ang.core.ConnectionAdBlock.LAN_ACCESS_SETTING, false)

        // Configure IPv4 settings
        val fox = com.v2ray.ang.core.FoxAccounts.resolveProfile(this, MmkvManager.getSelectServer()?.let { MmkvManager.decodeServerConfig(it) }) != null
        builder.setMtu(if (fox) minOf(SettingsManager.getVpnMtu(), 1400) else SettingsManager.getVpnMtu())
        builder.addAddress(vpnConfig.ipv4Client, 30)

        // Configure routing rules
        if (bypassLan) {
            AppConfig.ROUTED_IP_LIST.forEach {
                val addr = it.split('/')
                builder.addRoute(addr[0], addr[1].toInt())
            }
        } else {
            builder.addRoute("0.0.0.0", 0)
        }

        // Configure IPv6 if enabled
        if (ipv6) {
            builder.addAddress(vpnConfig.ipv6Client, 126)
            if (bypassLan) {
                builder.addRoute("2000::", 3) // Currently only 1/8 of total IPv6 is in use
            } else {
                builder.addRoute("::", 0)
            }
        }

        // Configure DNS servers
        //if (MmkvManager.decodeSettingsBool(AppConfig.PREF_LOCAL_DNS_ENABLED) == true) {
        //  builder.addDnsServer(PRIVATE_VLAN4_ROUTER)
        //} else {
        addVpnDnsServers(SettingsManager.getVpnDnsServers(), ipv6, { builder.addDnsServer(it) }) { _, e ->
            // Android may include the address in the exception message; keep logs categorical.
            LogUtil.w(AppConfig.TAG, "StartCore-VPN: Android rejected a configured DNS server (${e.javaClass.simpleName})")
        }

        //builder.setSession(V2RayServiceManager.getRunningServerName())
    }

    /**
     * Configures the VPN's metering and HTTP proxy.
     *
     * @param builder The VPN Builder to configure
     */
    private fun configurePlatformFeatures(builder: Builder) {
        // These platform APIs were added in Android 10; older test targets retain
        // their platform defaults. This does not lower our supported minimum.
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return
        builder.setMetered(false)
        if (SettingsManager.isAppendingHttpProxy()) {
            builder.setHttpProxy(ProxyInfo.buildDirectProxy(LOOPBACK, SettingsManager.getHttpPort()))
        }
    }

    /**
     * Configures per-app proxy rules for the VPN builder.
     *
     * - If per-app proxy is not enabled, disallow the VPN service's own package.
     * - If no apps are selected, disallow the VPN service's own package.
     * - If bypass mode is enabled, disallow all selected apps (including self).
     * - If proxy mode is enabled, only allow the selected apps (excluding self).
     *
     * @param builder The VPN Builder to configure.
     */
    private fun configurePerAppProxy(builder: Builder) {
        val selfPackageName = BuildConfig.APPLICATION_ID

        // If per-app proxy is not enabled, disallow the VPN service's own package and return
        if (MmkvManager.decodeSettingsBool(AppConfig.PREF_PER_APP_PROXY) == false) {
            builder.addDisallowedApplication(selfPackageName)
            return
        }

        // If no apps are selected, disallow the VPN service's own package and return
        val apps = MmkvManager.decodeSettingsStringSet(AppConfig.PREF_PER_APP_PROXY_SET)
        if (apps.isNullOrEmpty()) {
            builder.addDisallowedApplication(selfPackageName)
            return
        }

        val bypassApps = MmkvManager.decodeSettingsBool(AppConfig.PREF_BYPASS_APPS)
        // Handle the VPN service's own package according to the mode
        if (bypassApps) apps.add(selfPackageName) else apps.remove(selfPackageName)

        apps.forEach {
            try {
                if (bypassApps) {
                    // In bypass mode, disallow the selected apps
                    builder.addDisallowedApplication(it)
                } else {
                    // In proxy mode, only allow the selected apps
                    builder.addAllowedApplication(it)
                }
            } catch (e: PackageManager.NameNotFoundException) {
                LogUtil.e(AppConfig.TAG, "StartCore-VPN: Selected app is unavailable")
            }
        }
    }

    /**
     * Runs the tun2socks process.
     * Starts the tun2socks process with the appropriate parameters.
     */
    private fun runTun2socks(): Boolean {
        if (SettingsManager.isUsingHevTun()) {
            tun2SocksService = TProxyService(
                context = applicationContext,
                vpnInterface = mInterface,
                isRunningProvider = { isRunning },
                restartCallback = { runTun2socks() }
            )
        } else {
            tun2SocksService = null
        }

        return Tun2SocksControl.startMayGoOn(tun2SocksService) { it.startTun2Socks() }
    }

    private fun stopAllService(isForced: Boolean = true) {
        if (!tornDown.compareAndSet(false, true)) return
        try {
            tearDownOwnedVpn(isForced)
        } finally {
            val lease = foxWarpVpnLease
            foxWarpVpnLease = null
            runCatching { lease?.close() }
        }
    }

    private fun tearDownOwnedVpn(isForced: Boolean) {
//        val configName = defaultDPreference.getPrefString(PREF_CURR_CONFIG_GUID, "")
//        val emptyInfo = VpnNetworkInfo()
//        val info = loadVpnNetworkInfo(configName, emptyInfo)!! + (lastNetworkInfo ?: emptyInfo)
//        saveVpnNetworkInfo(configName, info)
        unlockStart()
        isRunning = false

        tun2SocksService?.stopTun2Socks()
        tun2SocksService = null
        lastUnderlyingNetworks = null

        RootLanSharing.stopClientSharing(this)

        CoreServiceManager.stopCoreLoop(this)

        if (isForced) {
            //stopSelf has to be called ahead of mInterface.close(). otherwise v2ray core cannot be stooped
            //It's strage but true.
            //This can be verified by putting stopself() behind and call stopLoop and startLoop
            //in a row for several times. You will find that later created v2ray core report port in use
            //which means the first v2ray core somehow failed to stop and release the port.
            stopSelf()

        }
        run {
            // Close on the lifecycle worker after the core's stop operation.
            try {
                if (::mInterface.isInitialized) {
                    mInterface.close()
                    LogUtil.i(AppConfig.TAG, "StartCore-VPN: VPN interface closed")
                }
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "StartCore-VPN: Failed to close interface (${e.javaClass.simpleName})")
            }
        }
    }

    fun tryLockStart(): Boolean {
        LogUtil.w(AppConfig.TAG, "StartCore-VPN: tryLockStart: ${isStartingLock.get()}")
        return isStartingLock.compareAndSet(false, true)
    }

    fun unlockStart() {
        isStartingLock.set(false)
        LogUtil.w(AppConfig.TAG, "StartCore-VPN: unlockStart")
    }
}

/**
 * PattNG: establishes the VPN interface through [establish], and when that fails while the interface takes IPv6,
 * once more through [establishWithoutIpv6]: a kernel with IPv6 turned off refuses the IPv6 address, and the VPN
 * then runs on IPv4 alone, its DNS servers included ([addVpnDnsServers]), which blocks IPv6 for the apps it covers.
 * A failure without IPv6 stays a failure. Needed for as long as the interface takes IPv6 by default.
 */
internal fun <T> establishFallingBackToIpv4(
    ipv6: Boolean,
    establish: () -> T,
    establishWithoutIpv6: () -> T,
    onIpv6Refused: (Exception) -> Unit,
): T {
    if (!ipv6) {
        return establish()
    }
    return try {
        establish()
    } catch (e: Exception) {
        onIpv6Refused(e)
        establishWithoutIpv6()
    }
}

/**
 * PattNG: adds the VPN interface's DNS servers, the addresses among [servers], through [add], which is
 * VpnService.Builder.addDnsServer: it refuses a loopback or wildcard (0.0.0.0, ::) address, or one it cannot read,
 * with an IllegalArgumentException, and such a server is skipped ([onRefused]) rather than ending the start. On an
 * interface without [ipv6], whether the user turned it off or the kernel refused it, IPv6 ones are left out: a DNS
 * server allows its address family on the VPN (addDnsServer, allowFamily), so Android would leave the VPN's IPv6
 * unblocked, and IPv6 would go around the VPN. When the servers given leave none, or none were given to an interface
 * without IPv6, [AppConfig.DNS_VPN], as the default network's servers would be used otherwise; none given with IPv6
 * stays none. Returns the servers added.
 */
internal fun addVpnDnsServers(
    servers: List<String>,
    ipv6: Boolean,
    add: (String) -> Unit,
    onRefused: (String, IllegalArgumentException) -> Unit,
): List<String> {
    val added = servers.filter { Utils.isPureIpAddress(it) && (ipv6 || !it.contains(':')) }.filter {
        try {
            add(it)
            true
        } catch (e: IllegalArgumentException) {
            onRefused(it, e)
            false
        }
    }
    if (added.isNotEmpty() || (ipv6 && servers.isEmpty())) {
        return added
    }
    add(AppConfig.DNS_VPN)
    return listOf(AppConfig.DNS_VPN)
}
