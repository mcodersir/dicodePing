package com.v2ray.ang.core

import com.v2ray.ang.ui.shortcuts.RouteShortcutStore

import android.app.Activity
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.os.Build
import android.os.ParcelFileDescriptor
import android.system.OsConstants
import androidx.core.content.ContextCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.contracts.IDialerService
import com.v2ray.ang.contracts.ServiceControl
import com.v2ray.ang.dto.ConnectionTestResult
import com.v2ray.ang.dto.OutboundTrafficStat
import com.v2ray.ang.dto.SubscriptionUpdateMessage
import com.v2ray.ang.dto.TestServiceMessage
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.BrowserDialerMode
import com.v2ray.ang.extension.delay
import com.v2ray.ang.extension.isNotNullEmpty
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.NotificationManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.handler.TrafficStatsManager
import com.v2ray.ang.handler.SpeedtestManager
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.service.CoreProxyOnlyService
import com.v2ray.ang.service.CoreRootService
import com.v2ray.ang.service.CoreVpnService
import com.v2ray.ang.service.DialerNativeService
import com.v2ray.ang.service.DialerWebviewService
import com.v2ray.ang.service.NetworkMonitor
import com.v2ray.ang.util.ConnectionDiagnosticEvent
import com.v2ray.ang.util.ConnectionDiagnosticRecord
import com.v2ray.ang.util.DiagnosticArchive
import com.v2ray.ang.util.DiagnosticEntryRoute
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.async
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import libv2ray.CoreCallbackHandler
import libv2ray.CoreController
import libv2ray.ProcessFinder
import java.lang.ref.SoftReference
import java.net.InetSocketAddress

object CoreServiceManager {

    private const val AETHER_WARM_UP_MS = 30_000L

    private val coreController: CoreController = CoreNativeManager.newCoreController(CoreCallback())
    private val mMsgReceive = ReceiveMessageHandler()
    private var currentConfig: ProfileItem? = null
    private var currentGuid: String? = null
    private val sessionOwner = CoreSessionOwner<Service>()
    private val pendingRestarts = java.util.concurrent.ConcurrentHashMap<Service, String>()

    /** A new start can reach the same Android instance while its old stopSelf is still pending. */
    fun deferStartUntilDestroyed(owner: Service, version: String) {
        if (LauncherManager.isConnectionRequestCurrent(version)) pendingRestarts[owner] = version
        owner.stopSelf()
    }

    /** Called on the serial lifecycle worker after onDestroy and resource cleanup. */
    fun serviceDestroyed(owner: Service) {
        val version = pendingRestarts.remove(owner) ?: return
        ContextCompat.getMainExecutor(owner).execute {
            if (LauncherManager.isConnectionRequestCurrent(version)) LauncherManager.startService(owner, requestVersion = version)
        }
    }

    @Volatile private var foxProcess: FoxProcess? = null
    @Volatile private var singBoxProcess: SingBoxProcess? = null
    fun cancelFoxStartup(owner: Service? = null) { if (owner == null || sessionOwner.owns(owner)) { foxProcess?.cancel(); singBoxProcess?.cancel() } }

    /** The Aether core the running configuration depends on, null when it has no Aether outbound. */
    private var currentAether: AetherCore? = null
    private var processFinder: XrayProcessFinder? = null
    private var browserDialer: IDialerService? = null

    /** Written on the main thread and read by the reload thread, which tells a stop by it. */
    @Volatile
    private var networkMonitor: NetworkMonitor? = null
    private val connectionTestScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val automaticCheckAdmission = DaemonAutomaticCheckAdmission()
    private val moduleLifecycle = AndroidModuleLifecycle514(android.os.SystemClock::elapsedRealtime)
    @Volatile private var smartModuleRuntime: AndroidSmartRoutePolicy.Runtime? = null

    /** Owns the Aether warm-up wait; cancelled on every start and stop so a stale wait cannot report. */
    private val aetherScope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private var aetherWarmUpJob: Job? = null

    /** Set once an Aether exit has stopped the service, so a second report of the same exit is a no-op. */
    @Volatile
    private var aetherExitHandled = false

    @Volatile
    private var isReloading = false
    @Volatile private var isStarting = false

    /** Tun descriptor the core was started with, null in the proxy only and root run modes. */
    private var currentVpnInterface: ParcelFileDescriptor? = null

    var serviceControl: SoftReference<ServiceControl>? = null
        set(value) {
            field = value
            val service = value?.get()?.getService()
            CoreNativeManager.initCoreEnv(service)
            if (service != null && processFinder == null) {
                processFinder = XrayProcessFinder(service)
                coreController.registerProcessFinder(processFinder)
            }
        }

    /**
     * Checks if the V2Ray service is running.
     * @return True if the service is running, false otherwise.
     */
    fun isRunning() = coreController.isRunning

    /**
     * Whether the service is up; see [ReloadOutcome.serviceRuns]. [isRunning] is Xray alone, which a
     * reload has stopped for a moment. What answers a state query, or decides between a start and a
     * stop, goes by this one.
     */
    fun isServiceRunning() = isStarting || ReloadOutcome.serviceRuns(
        coreRunning = isRunning(),
        reloading = isReloading,
        stoppedMeanwhile = networkMonitor == null,
    )

    /**
     * Gets the name of the currently running server.
     * @return The name of the running server.
     */
    fun getRunningServerName() = currentConfig?.remarks.orEmpty()

    /**
     * Refer to the official documentation for [registerReceiver](https://developer.android.com/reference/androidx/core/content/ContextCompat#registerReceiver(android.content.Context,android.content.BroadcastReceiver,android.content.IntentFilter,int):
     * `registerReceiver(Context, BroadcastReceiver, IntentFilter, int)`.
     * Starts the V2Ray core service.
     */
    fun startCoreLoop(vpnInterface: ParcelFileDescriptor?, owner: Service? = null): Boolean {
        if (isRunning()) {
            LogUtil.w(AppConfig.TAG, "StartCore-Manager: Core already running")
            return false
        }

        val service = owner ?: getService()
        if (service == null || (owner != null && getService() !== owner)) {
            LogUtil.e(AppConfig.TAG, "StartCore-Manager: Service is null")
            return false
        }

        val requestVersion = LauncherManager.connectionRequestVersion()
        var automaticGeneration: String? = null
        try {
            sessionOwner.claim(service)
            val generation = automaticCheckAdmission.begin()
            automaticGeneration = generation
            moduleLifecycle.begin(generation)
            isStarting = true
            doStartCoreLoop(service, vpnInterface, requestVersion, generation)
            return true
        } catch (e: Exception) {
            automaticGeneration?.let {
                automaticCheckAdmission.invalidate(it)
                moduleLifecycle.launchFailed(it)
            }
            if (LauncherManager.isConnectionRequestCurrent(requestVersion))
                MmkvManager.getSelectServer()?.let(AetherTransportDiscovery::recordFailure)
            val message = e.message?.takeUnless { it.isBlank() } ?: e.javaClass.simpleName
            LogUtil.e(AppConfig.TAG, "StartCore-Manager: $message", e)
            if (LauncherManager.isConnectionRequestCurrent(requestVersion)) {
                MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_START_FAILURE, userFacingReason(e))
                NotificationManager.cancelNotification()
            }
            return false
        } finally { isStarting = false }
    }

    /**
     * A start or reload failure whose message is a localized resource string, meant for the main
     * screen. Every other failure reaches the UI without a reason: its message is technical and
     * belongs in the log, and the UI shows only resource text.
     */
    private class StartFailure(message: String) : RuntimeException(message)

    private fun userFacingReason(e: Exception): String = when (e) {
        is StartFailure -> e.message.orEmpty()
        is FoxError -> getService()?.getString(R.string.fox_start_error, e.code).orEmpty()
        else -> ""
    }

    @Throws(Exception::class)
    private fun doStartCoreLoop(service: Service, vpnInterface: ParcelFileDescriptor?, requestVersion: String, automaticGeneration: String) {
        val mFilter = IntentFilter(AppConfig.BROADCAST_ACTION_SERVICE)
        mFilter.addAction(Intent.ACTION_SCREEN_ON)
        mFilter.addAction(Intent.ACTION_SCREEN_OFF)
        mFilter.addAction(Intent.ACTION_USER_PRESENT)
        ContextCompat.registerReceiver(service, mMsgReceive, mFilter, Utils.receiverFlags())

        currentVpnInterface = vpnInterface
        launchCore(service, vpnInterface, startVersion = requestVersion, automaticGeneration = automaticGeneration)
        startNetworkMonitor(service)
    }

    @Throws(Exception::class)
    private fun launchCore(
        service: Service,
        vpnInterface: ParcelFileDescriptor?,
        isReload: Boolean = false,
        startVersion: String = LauncherManager.connectionRequestVersion(),
        prepared: CoreConfigManager.RuntimeLaunchPreferences? = null,
        automaticGeneration: String? = null,
    ) {
        val coreLaunchStartedAt = android.os.SystemClock.elapsedRealtime()
        // Geo loaders stat/mmap files directly. Do not wait for the main screen's
        // asynchronous preload: a tile, widget or first Connect can start before it.
        SettingsManager.initAssets(service, service.assets)
        val guid = prepared?.guid ?: MmkvManager.getSelectServer() ?: error("No server selected")
        val config = prepared?.profile ?: MmkvManager.decodeServerConfig(guid) ?: error("Failed to decode server config")

        LogUtil.i(AppConfig.TAG, "StartCore-Manager: Starting core loop")
        val mode = when (service) {
            is CoreVpnService -> AndroidManagedModules.Mode.Vpn
            is CoreProxyOnlyService -> AndroidManagedModules.Mode.ProxyOnly
            is CoreRootService -> AndroidManagedModules.Mode.Root
            else -> AndroidManagedModules.Mode.Unknown
        }
        val result = CoreConfigManager.getV2rayConfig(
            service, guid, prepared, config, smartMode = mode,
            previousSmart = smartModuleRuntime, reuseSmart = isReload, smartSession = startVersion,
        )
        if (!result.status) {
            if (result.localizedError) throw StartFailure(result.errorMessage)
            error(result.errorMessage.ifBlank { "Failed to get V2Ray config" })
        }

        cancelAetherWarmUp()
        // Starting a configuration ends the config tests, whatever the configuration: that is what a start
        // means to the user, and the tests spawn Aether cores of their own, which a session's core must not
        // come up beside, on the same key or with Psiphon on the same datastore. The same goes for the test
        // phase of subscription updates, whose downloads go on. A reload keeps the session's place and
        // leaves the tests alone.
        if (!isReload) {
            MessageHelper.sendMsg2TestService(service, TestServiceMessage(key = AppConfig.MSG_MEASURE_CONFIG_CANCEL))
            MessageHelper.sendMsg2SubscriptionService(
                service,
                SubscriptionUpdateMessage(AppConfig.MSG_SUB_UPDATE_CANCEL_TEST, forcedUpdate = false)
            )
        }
        // One core serves every Aether outbound of the configuration: the selected profile itself, a hop
        // of its chain, a routing target, a policy-group member, or the SOCKS outbounds of a custom
        // configuration that asks for it with aetherCommand. It listens on the port its arguments name.
        val aether = result.aetherCore
        if (aether != null) {
            if (!AetherCoreManager.isSupported(service)) {
                throw StartFailure(service.getString(R.string.aether_unsupported_abi))
            }
            // Xray would take the port first, and the Aether outbound would dial the configuration's own inbound.
            val aetherPort = aether.ports.firstOrNull { AetherDependency.inboundListensOn(result.content, it) }
            if (aetherPort != null) {
                LogUtil.w(
                    AppConfig.TAG,
                    "StartCore-Manager: ${service.javaClass.simpleName} ${if (isReload) "reload" else "start"} refused, " +
                        "an inbound of the configuration listens on the Aether port $aetherPort, guid=$guid"
                )
                // A reload still has the previous session's core; without Xray it serves nothing.
                AetherCoreManager.stop()
                throw StartFailure(service.getString(R.string.aether_listen_port_taken))
            }
        }
        // A reload keeps the existing Aether core alive if its configuration and exit did not change,
        // avoiding costly WARP/MASQUE re-registration and teardown across transient cellular blips.
        val keepRunningAether = isReload && aether != null && aether == currentAether && AetherCoreManager.isRunning
        if (!keepRunningAether) {
            AetherCoreManager.stop()
        }

        foxProcess?.close(); foxProcess = null
        singBoxProcess?.close(); singBoxProcess = null
        FoxAutomaticWarpActivation.publishActiveRoute(service, null)
        FoxAutomaticWarpActivation.publishActiveSession(service, null)
        // The helper and its exit callback may outlive this Service instance while closing.
        val mainExecutor = ContextCompat.getMainExecutor(service.applicationContext)
        try {
            result.singBoxConfig?.let { nativeConfig ->
                val helper = SingBoxProcess(service); singBoxProcess = helper
                helper.start(nativeConfig, result.singBoxPort) {
                    mainExecutor.execute {
                        if (singBoxProcess === helper && isServiceRunning()) serviceControl?.get()?.stopService()
                    }
                }
            }
            val foxUsesXrayEntryUpstream = result.foxAccountId != null && result.foxUpstreamSocksPort > 0 && aether == null
            var aetherStartedEarly = keepRunningAether
            if (result.foxAccountId != null && result.foxUpstreamSocksPort > 0 && aether != null && !keepRunningAether) {
                aetherExitHandled = false
                AetherCoreManager.start(service, aether, afterProbes = !isReload) { onAetherExit(guid) }
                aetherStartedEarly = true
                kotlinx.coroutines.runBlocking { AetherCoreManager.awaitListening(AETHER_WARM_UP_MS) }
            }
            if (!foxUsesXrayEntryUpstream) {
                result.foxAccountId?.let { id ->
                    val upstreamPort = result.foxUpstreamSocksPort.takeIf { it > 0 }
                    val warpOwner = if (upstreamPort == null) FoxAutomaticWarpActivation.owner(service, result.foxCountry) else null
                    val helper = FoxProcess(service, warpOwner, upstreamPort); foxProcess = helper
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_CONNECTING, service.getString(R.string.fox_connecting))
                    NotificationManager.setStatusLine(service.getString(R.string.fox_connecting))
                    val boundPort = helper.start(id, result.foxCountry, result.foxPort) {
                        mainExecutor.execute {
                            if (foxProcess === helper && isServiceRunning()) {
                                recordConnectionDiagnostic(ConnectionDiagnosticEvent.FOX_HELPER_EXITED)
                                LogUtil.e(AppConfig.TAG, "Fox stopped; stopping VPN without a direct fallback")
                                serviceControl?.get()?.stopService()
                            }
                        }
                    }
                    result.content = updateFoxOutboundPort(result.content, result.foxPort, boundPort)
                    result.foxPort = boundPort
                }
            }

            smartModuleRuntime = result.smartRuntime
            automaticGeneration?.let {
                val evidence = result.moduleRuntimeEvidence
                val port = if (evidence?.appliedModuleValues?.postConnectCheck != true || aether != null) null
                    else ActiveRouteDiagnostic514.eligiblePort(result.content)
                moduleLifecycle.configure(it, evidence, port)
            }
            launchNativeCore(
                service, guid, config, aether, result.content, vpnInterface, isReload,
                startVersion, coreLaunchStartedAt, automaticGeneration,
                aetherAlreadyStarted = aetherStartedEarly,
            )
            if (foxUsesXrayEntryUpstream) {
                result.foxAccountId?.let { id ->
                    val helper = FoxProcess(service, null, result.foxUpstreamSocksPort); foxProcess = helper
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_CONNECTING, service.getString(R.string.fox_connecting))
                    NotificationManager.setStatusLine(service.getString(R.string.fox_connecting))
                    helper.start(id, result.foxCountry, result.foxPort, fixedListenPort = true) {
                        mainExecutor.execute {
                            if (foxProcess === helper && isServiceRunning()) {
                                recordConnectionDiagnostic(ConnectionDiagnosticEvent.FOX_HELPER_EXITED)
                                LogUtil.e(AppConfig.TAG, "Fox stopped; stopping VPN without a direct fallback")
                                serviceControl?.get()?.stopService()
                            }
                        }
                    }
                }
            }
            if (result.foxAccountId != null && foxProcess?.isAlive != true) throw StartFailure("Fox helper stopped during connection startup")
            result.foxAccountId?.let { id ->
                FoxAutomaticWarpActivation.publishActiveSession(service, FoxLiveSession(id, guid, result.foxCountry.uppercase(java.util.Locale.ROOT)))
            }
            foxProcess?.entryRoute?.let { FoxAutomaticWarpActivation.publishActiveRoute(service, it) }
            if (result.singBoxConfig != null && singBoxProcess?.isAlive != true) throw StartFailure("sing-box stopped during connection startup")
        } catch (e: Exception) {
            // Setup failed after this attempt spawned the Aether process; release it with the rest.
            AetherCoreManager.stop()
            foxProcess?.close(); foxProcess = null
            singBoxProcess?.close(); singBoxProcess = null
            FoxAutomaticWarpActivation.publishActiveRoute(service, null)
            FoxAutomaticWarpActivation.publishActiveSession(service, null)
            if (sessionOwner.owns(service)) smartModuleRuntime = null
            automaticGeneration?.let(moduleLifecycle::launchFailed)
            throw e
        }
    }

    private fun updateFoxOutboundPort(content: String, expectedPort: Int, boundPort: Int): String {
        val bridge = com.google.gson.JsonParser.parseString(content).asJsonObject
        val outbounds = bridge.getAsJsonArray("outbounds")
        val target = outbounds.firstOrNull { elem ->
            val ob = elem.asJsonObject
            if (ob.get("protocol")?.asString != "socks") return@firstOrNull false
            val settings = ob.getAsJsonObject("settings") ?: return@firstOrNull false
            val directMatch = settings.get("address")?.asString == AppConfig.LOOPBACK &&
                (settings.get("port")?.asInt == expectedPort || settings.get("port")?.asInt == 1080)
            val serverMatch = settings.getAsJsonArray("servers")?.firstOrNull()?.asJsonObject?.let { s ->
                s.get("address")?.asString == AppConfig.LOOPBACK &&
                    (s.get("port")?.asInt == expectedPort || s.get("port")?.asInt == 1080)
            } == true
            directMatch || serverMatch
        } ?: outbounds.firstOrNull { it.asJsonObject.get("tag")?.asString == "proxy" }
        val settings = target?.asJsonObject?.getAsJsonObject("settings")
        val servers = settings?.getAsJsonArray("servers")
        if (servers != null && servers.size() > 0) {
            servers.get(0).asJsonObject.addProperty("port", boundPort)
        } else {
            settings?.addProperty("port", boundPort)
        }
        return bridge.toString()
    }

    @Throws(Exception::class)
    private fun launchNativeCore(
        service: Service,
        guid: String,
        config: ProfileItem,
        aether: AetherCore?,
        content: String,
        vpnInterface: ParcelFileDescriptor?,
        isReload: Boolean,
        startVersion: String,
        coreLaunchStartedAt: Long,
        automaticGeneration: String?,
        aetherAlreadyStarted: Boolean = false,
    ) {
        currentConfig = config
        currentGuid = guid
        currentAether = aether
        var tunFd = vpnInterface?.fd ?: 0
        val dialerMode = BrowserDialerMode.from(config.browserDialerMode)
        val dialerAddr = if (dialerMode != null) {
            "127.0.0.1:${Utils.findRandomFreePort()}"
        } else {
            ""
        }
        if (SettingsManager.isUsingHevTun()) {
            tunFd = 0
        }

        NotificationManager.showNotification(currentConfig)
        if (dialerAddr.isNotNullEmpty()) {
            CoreNativeManager.reconcileBrowserDialer(dialerAddr)
        }
        coreController.startLoop(content, tunFd)

        if (!isRunning()) {
            error("Core failed to start")
        }

        // The Aether core dials out through an inbound of Xray, which listens once the start returns, so
        // the core starts after it rather than spending its first dials on a port nobody listens on yet.
        if (aether != null && !aetherAlreadyStarted) {
            // The tests were told to stop as this start began; the session's core waits for their cores to be gone.
            aetherExitHandled = false
            AetherCoreManager.start(service, aether, afterProbes = !isReload) { onAetherExit(guid) }
        }

        if (browserDialer != null) {
            browserDialer!!.stop()
            browserDialer = null
        }
        when (dialerMode) {
            BrowserDialerMode.OKHTTP -> {
                browserDialer = DialerNativeService()
                browserDialer!!.start(service, dialerAddr)
            }

            BrowserDialerMode.WEBVIEW -> {
                browserDialer = DialerWebviewService()
                browserDialer!!.start(service, dialerAddr)
            }

            else -> {}
        }

        if (aether != null && !aetherAlreadyStarted) {
            announceAetherWarmUp(service, guid, isReload, startVersion, coreLaunchStartedAt, automaticGeneration)
        } else {
            announceStarted(service, isReload, guid, startVersion, coreLaunchStartedAt, automaticGeneration)
        }
        NotificationManager.startSpeedNotification()
        LogUtil.i(AppConfig.TAG, "StartCore-Manager: Core started successfully")
    }

    /**
     * Xray is up as soon as it starts, but an Aether profile carries no traffic until the Aether
     * process has scanned and connected, which can take minutes. Clients are told the service is
     * running right away, the main screen and the notification show the connecting state, and the
     * start-success signal follows once the Aether SOCKS listener accepts connections.
     */
    private fun announceAetherWarmUp(
        service: Service, guid: String, isReload: Boolean, startVersion: String, coreLaunchStartedAt: Long,
        automaticGeneration: String?,
    ) {
        val connecting = service.getString(R.string.aether_core_connecting)
        MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_RUNNING, "")
        MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_CONNECTING, connecting)
        NotificationManager.setStatusLine(connecting)
        aetherWarmUpJob = aetherScope.launch {
            var listening = false
            while (isActive && !listening && AetherCoreManager.isRunning) {
                listening = AetherCoreManager.awaitListening(AETHER_WARM_UP_MS)
            }
            when (AetherCoreManager.warmUpOutcome(listening, isActive, isRunning())) {
                AetherCoreManager.WarmUpOutcome.ABANDONED -> Unit
                // The core's exit callback reports it as well; the service stops on whichever comes first.
                AetherCoreManager.WarmUpOutcome.CORE_EXITED -> onAetherExit(guid)
                AetherCoreManager.WarmUpOutcome.LISTENING -> {
                    NotificationManager.setStatusLine(null)
                    announceStarted(service, isReload, guid, startVersion, coreLaunchStartedAt, automaticGeneration)
                }
            }
        }
    }

    // Core/TUN readiness and Internet reachability are separate. A blocked or
    // unavailable test URL must never tear down a healthy VPN session. Explicit
    // latency tests still validate real HTTP responses through the selected route.
    private fun recordConnectionDiagnostic(event: ConnectionDiagnosticEvent, durationMillis: Long? = null) {
        val fox = foxProcess
        DiagnosticArchive.recordConnection(event, DiagnosticEntryRoute.fromFoxState(fox != null, fox?.entryRoute), durationMillis)
    }

    private fun announceStarted(
        service: Service, isReload: Boolean, guid: String, startVersion: String, coreLaunchStartedAt: Long,
        automaticGeneration: String?,
    ) {
        if (!isRunning()) return
        val currentIntent = LauncherManager.isConnectionRequestCurrent(startVersion)
        if (currentIntent) {
            // Measure this launch only; a superseded request cannot add a preparation sample.
            recordConnectionDiagnostic(
                ConnectionDiagnosticEvent.READY,
                ConnectionDiagnosticRecord.coreLaunchDuration(coreLaunchStartedAt, android.os.SystemClock.elapsedRealtime()),
            )
            // Save actual daemon readiness; shortcut history never blocks VPN startup.
            runCatching { RouteShortcutStore.recordReady(guid) }
        }
        NotificationManager.setStatusLine(null)
        val readyToken = automaticGeneration?.takeIf {
            currentIntent && moduleLifecycle.ready(it) && !isReload
        }?.let(automaticCheckAdmission::markReady)
        MessageHelper.sendMsg2UI(
            service,
            if (isReload) AppConfig.MSG_STATE_RUNNING else AppConfig.MSG_STATE_START_SUCCESS,
            if (isReload) "" else startVersion,
            requestId = readyToken,
        )
    }

    private fun isAetherWarmingUp(): Boolean = aetherWarmUpJob?.isActive == true

    private fun cancelAetherWarmUp() {
        aetherWarmUpJob?.cancel()
        aetherWarmUpJob = null
        NotificationManager.setStatusLine(null)
    }

    /**
     * Stops the service once the Aether core is gone while Xray still runs. Reached from the
     * core's exit callback and from the warm-up wait, so the stop happens once per session.
     */
    private fun onAetherExit(guid: String) {
        val control = serviceControl?.get() ?: return
        val service = control.getService()
        ContextCompat.getMainExecutor(service).execute {
            if (aetherExitHandled || AetherCoreManager.isRunning || !isRunning() || serviceControl?.get() !== control) return@execute
            aetherExitHandled = true
            AetherTransportDiscovery.recordFailure(guid)
            LogUtil.e(
                AppConfig.TAG,
                "StartCore-Manager: Aether core exited while running, stopping ${service.javaClass.simpleName}, guid=$guid"
            )
            MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_START_FAILURE, service.getString(AetherCoreManager.stoppedMessage()))
            control.stopService()
        }
    }

    /**
     * Stops the V2Ray core service.
     * Unregisters broadcast receivers, stops notifications, and shuts down plugins.
     * @return True if the core was stopped successfully, false otherwise.
     */
    fun stopCoreLoop(owner: Service? = null): Boolean {
        // onDestroy may be delivered after a replacement service has started.
        // An old teardown must never kill its successor or broadcast a false disconnect.
        if (owner != null && !sessionOwner.release(owner)) return false
        automaticCheckAdmission.invalidate()
        moduleLifecycle.invalidate()
        smartModuleRuntime = null
        if (isServiceRunning()) recordConnectionDiagnostic(ConnectionDiagnosticEvent.STOPPING)
        isStarting = false
        foxProcess?.close(); foxProcess = null
        singBoxProcess?.close(); singBoxProcess = null
        connectionTestScope.coroutineContext.cancelChildren()
        val service = owner ?: getService() ?: return false

        FoxAutomaticWarpActivation.publishActiveRoute(service, null)
        FoxAutomaticWarpActivation.publishActiveSession(service, null)
        networkMonitor?.unregister()
        networkMonitor = null
        currentVpnInterface = null
        // First, so that nothing further down posts the notification again: the proxy-only and the
        // root service tear down in onDestroy, out of the foreground already, where a post outlives them.
        NotificationManager.cancelNotification()
        cancelAetherWarmUp()
        flushFinalTrafficStats()
        AetherCoreManager.stop()

        if (isRunning()) {
            try {
                coreController.stopLoop()
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "StartCore-Manager: Failed to stop V2Ray loop", e)
            }
        }
        currentGuid = null
        currentAether = null

        // Close existing browser dialer
        CoreNativeManager.reconcileBrowserDialer("")
        if (browserDialer != null) {
            browserDialer!!.stop()
            browserDialer = null
        }

        MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_STOP_SUCCESS, "")

        try {
            service.unregisterReceiver(mMsgReceive)
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "StartCore-Manager: Failed to unregister receiver", e)
        }

        return true
    }

    internal fun currentSessionGuid(): String? = currentGuid

    private fun flushFinalTrafficStats() {
        if (!isRunning()) return
        val sessionGuid = currentGuid ?: MmkvManager.getSelectServer() ?: return
        var uplink = 0L
        var downlink = 0L
        runCatching {
            queryAllOutboundTrafficStats().forEach { stat ->
                if (stat.tag != AppConfig.TAG_EXIT_NODE && stat.tag != AppConfig.TAG_BLOCKED) {
                    when (stat.direction) {
                        AppConfig.UPLINK -> uplink += stat.value
                        AppConfig.DOWNLINK -> downlink += stat.value
                    }
                }
            }
        }
        if (uplink > 0L || downlink > 0L) {
            TrafficStatsManager.record(sessionGuid, uplink, downlink)
        }
    }

    /**
     * Subscribes to upstream network changes for whichever run mode is active.
     * All three services share this manager, so the tunnel recovers from a handover in proxy only
     * and root mode as well, not just behind the VPN interface.
     */
    private fun startNetworkMonitor(service: Service) {
        if (networkMonitor != null) return

        val connectivity = service.getSystemService(Context.CONNECTIVITY_SERVICE) as? ConnectivityManager ?: return
        networkMonitor = NetworkMonitor(
            connectivity = connectivity,
            onUnderlyingNetworksChanged = { networks -> serviceControl?.get()?.setUnderlyingNetworks(networks) },
            onHandover = { com.v2ray.ang.service.CoreLifecycleWorker.executor.execute { reloadCore() } },
        ).also { it.register() }
    }

    /**
     * Restarts the core in place after the upstream network changed: the service, the notification
     * and the VPN interface all stay up, so nothing of this is visible.
     *
     * The config is rebuilt on purpose, outbound server domains are resolved while building it and
     * an address resolved on a network that is gone can be unusable on the new one.
     *
     * @return True if the core is running again.
     */
    private fun reloadCore(): Boolean {
        if (isReloading) return false
        val service = getService() ?: return false
        if (!isRunning()) return false
        // Only a monitor asks for a reload, and a stop clears it: without one the service is going down
        // already, and a stop that arrives during the reload is told by it afterwards.
        val monitor = networkMonitor ?: return false

        val tunFd = currentVpnInterface
        val startVersion = LauncherManager.connectionRequestVersion()
        val guid = MmkvManager.getSelectServer() ?: return isRunning()
        val profile = MmkvManager.decodeServerConfig(guid) ?: return isRunning()
        fun ownsReload(): Boolean = !isReloading && isRunning() && networkMonitor === monitor &&
            getService() === service && sessionOwner.owns(service) && currentVpnInterface === tunFd &&
            LauncherManager.isConnectionRequestCurrent(startVersion) && MmkvManager.getSelectServer() == guid

        fun deferForModules(): Boolean {
            // Keep the existing core and its existing filters. Report a deferred reload
            // without publishing START_FAILURE (which would incorrectly mark it disconnected).
            if (ownsReload()) {
                LogUtil.w(AppConfig.TAG, "Core reload deferred: module preferences unavailable or changed")
                NotificationManager.setStatusLine(service.getString(R.string.connection_modules_reload_deferred))
            }
            return isRunning()
        }

        val prepared = try {
            CoreConfigManager.prepareRuntimeLaunch(service, guid, profile)
        } catch (_: CoreConfigManager.ModulePreferencesUnavailable) {
            return deferForModules()
        } catch (_: Exception) {
            if (ownsReload()) LogUtil.w(AppConfig.TAG, "Core reload deferred: profile preparation failed")
            return isRunning()
        }
        // A stop, a replacement start, or a same-ID edit may have arrived during preparation.
        // Never rebuild the selection or module snapshot after stopping the old core.
        if (MmkvManager.decodeServerConfig(guid) != profile || !ownsReload()) return isRunning()
        if (!prepared.modulePreferencesStillCurrent()) return deferForModules()
        if (!ownsReload()) return isRunning()

        try {
            isReloading = true
            automaticCheckAdmission.invalidate()
            moduleLifecycle.invalidate()
            val reloadGeneration = automaticCheckAdmission.begin()
            moduleLifecycle.begin(reloadGeneration)
            connectionTestScope.coroutineContext.cancelChildren()
            recordConnectionDiagnostic(ConnectionDiagnosticEvent.RELOAD_STARTED)
            LogUtil.i(AppConfig.TAG, "StartCore-Manager: Core reload start...")

            coreController.stopLoop()
            launchCore(service, tunFd, isReload = true, startVersion = startVersion, prepared = prepared,
                automaticGeneration = reloadGeneration)

            LogUtil.i(AppConfig.TAG, "StartCore-Manager: Core reload finished")
        } catch (e: Exception) {
            val message = e.message?.takeUnless { it.isBlank() } ?: e.javaClass.simpleName
            if (networkMonitor === monitor) recordConnectionDiagnostic(ConnectionDiagnosticEvent.RELOAD_FAILED)
            LogUtil.e(AppConfig.TAG, "StartCore-Manager: Failed to reload core: $message", e)
            // After a stop the screen has been told of it, and after a new start its state is that start's to report.
            if (networkMonitor === monitor) {
                MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_START_FAILURE, userFacingReason(e))
            }
        } finally {
            isReloading = false
        }

        // No monitor at all means stopped and not started again; a new one belongs to a new start, which owns the cores.
        return when (ReloadOutcome.of(coreRunning = isRunning(), stoppedMeanwhile = networkMonitor == null)) {
            ReloadOutcome.KEEP_RUNNING -> true
            ReloadOutcome.STOP_SERVICE -> {
                stopServiceAfterFailedReload(monitor)
                false
            }

            ReloadOutcome.RELEASE_CORES -> {
                releaseAfterStoppedReload(service)
                false
            }
        }
    }

    /**
     * Stops the service once a reload has left Xray stopped; see [ReloadOutcome.STOP_SERVICE]. The
     * reload runs on a background thread, the stop goes through the service on the main thread.
     */
    private fun stopServiceAfterFailedReload(monitor: NetworkMonitor) {
        val control = serviceControl?.get() ?: return
        val service = control.getService()
        ContextCompat.getMainExecutor(service).execute {
            // A stop or a new start that arrived meanwhile has taken over.
            if (isRunning() || networkMonitor !== monitor || serviceControl?.get() !== control) return@execute
            LogUtil.e(
                AppConfig.TAG,
                "StartCore-Manager: reload left no core running, stopping ${service.javaClass.simpleName}, guid=${MmkvManager.getSelectServer()}"
            )
            control.stopService()
        }
    }

    /**
     * Releases what a reload started for a service that was stopped while it ran; see
     * [ReloadOutcome.RELEASE_CORES]. The teardown of that service has done the rest already.
     *
     * It runs on the main thread, where a service starts as well: a start that followed the stop,
     * such as the second half of a restart, is then either over, and what runs is its own, or has
     * not begun, and finds nothing left running. For the same reason Xray is stopped in place here
     * rather than in the background: a start that begins next must not meet the core of the reload.
     */
    private fun releaseAfterStoppedReload(service: Service) {
        ContextCompat.getMainExecutor(service).execute {
            if (networkMonitor != null) return@execute
            LogUtil.w(
                AppConfig.TAG,
                "StartCore-Manager: ${service.javaClass.simpleName} was stopped during a reload, releasing the cores the reload started, " +
                    "guid=${MmkvManager.getSelectServer()}"
            )
            NotificationManager.cancelNotification()
            cancelAetherWarmUp()
            AetherCoreManager.stop()
            try {
                coreController.stopLoop()
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "StartCore-Manager: Failed to stop the core a stopped reload started", e)
            }
            CoreNativeManager.reconcileBrowserDialer("")
            browserDialer?.stop()
            browserDialer = null
            // The reload may have announced a running or connecting service after the stop was reported.
            MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_STOP_SUCCESS, "")
        }
    }

    /**
     * Queries and resets all outbound traffic counters in one core call.
     * Go side format: tag,direction,value;tag,direction,value;
     */
    fun queryAllOutboundTrafficStats(): List<OutboundTrafficStat> {
        // The stats manager is gone once the core stops, querying it then reaches into freed state.
        if (!isRunning()) return emptyList()

        val payload = coreController.queryAllOutboundTrafficStats()

        val result = ArrayList<OutboundTrafficStat>()

        payload.split(';').forEach { entry ->
            if (entry.isBlank()) return@forEach

            val parts = entry.split(',', limit = 3)
            if (parts.size != 3) return@forEach

            val value = parts[2].toLongOrNull() ?: return@forEach

            result.add(
                OutboundTrafficStat(
                    tag = parts[0],
                    direction = parts[1],
                    value = value,
                )
            )
        }
//        LogUtil.d(AppConfig.TAG, "Queried outbound traffic stats: $result")
        return result
    }

    /**
     * Measures the connection delay for the current V2Ray configuration.
     * Tests with primary URL first, then falls back to alternative URL if needed.
     * Also fetches remote IP information if the delay test was successful.
     */
    private fun measureV2rayDelay(requestId: String) {
        val service = getService() ?: return
        val automaticVersion = AutomaticConnectionCheck.requestVersion(requestId)
        val manual = automaticVersion == null
        fun cancel() = MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_CANCEL, "", requestId)
        if (!isRunning() || isReloading ||
            automaticVersion?.let { !LauncherManager.isConnectionRequestCurrent(it) } == true) {
            cancel()
            return
        }
        if (!manual) {
            val generation = AutomaticConnectionCheck.requestGeneration(requestId)
            if (generation == null || connectionTestScope.coroutineContext[Job]?.children?.any { it.isActive } == true ||
                !automaticCheckAdmission.claim(generation)) {
                cancel()
                return
            }
            val ticket = moduleLifecycle.claim(generation)
            if (ticket == null) {
                cancel()
                return
            }
            fun current(): Boolean = !isReloading && isRunning() && moduleLifecycle.isCurrent(ticket) &&
                automaticCheckAdmission.isCurrent(generation) && LauncherManager.isConnectionRequestCurrent(automaticVersion)
            val actualSmartRuntime = smartModuleRuntime
            connectionTestScope.launch {
                try {
                    val enabled = AndroidSmartRuntime514.optionalCheckEnabled(actualSmartRuntime)
                    ensureActive()
                    if (!current()) {
                        cancel()
                        return@launch
                    }
                    val port = moduleLifecycle.start(ticket, enabled)
                    if (port == null) {
                        cancel()
                        return@launch
                    }
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_MODULE_RUNTIME_CHANGED, "")
                    val checkStarted = android.os.SystemClock.elapsedRealtime()
                    val activeGuid = currentGuid ?: MmkvManager.getSelectServer().orEmpty()
                    val exitLookup = async(Dispatchers.IO) { SpeedtestManager.getRemoteIPInfo() }
                    val time = ActiveRouteDiagnostic514.measure(port, SettingsManager.getDelayTestUrl())
                    val endpoint = withTimeoutOrNull(4_000L) { exitLookup.await() }
                    ensureActive()
                    if (current() && moduleLifecycle.finishMeasurement(ticket, time,
                            android.os.SystemClock.elapsedRealtime() - checkStarted)) {
                        if (endpoint != null && activeGuid.isNotBlank()) {
                            MmkvManager.encodeServerLocation(activeGuid, endpoint.country, endpoint.ipAddress)
                        }
                        withContext(Dispatchers.Main.immediate) {
                            if (current()) MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_RESULT,
                                ConnectionTestResult(
                                    delayMillis = time,
                                    country = endpoint?.country,
                                    ipAddress = endpoint?.ipAddress,
                                ), requestId)
                        }
                    }
                } catch (cancelled: CancellationException) {
                    moduleLifecycle.finishCancelled(ticket)
                    // Don't deliver any result from a revoked generation.
                    if (current()) cancel()
                    throw cancelled
                } catch (_: Exception) {
                    if (current()) {
                        moduleLifecycle.finishFailure(ticket)
                        cancel()
                    }
                } finally {
                    if (current()) MessageHelper.sendMsg2UI(service, AppConfig.MSG_MODULE_RUNTIME_CHANGED, "")
                }
            }
            return
        }

        // Manual checks still supersede all earlier work. Optional ones must never cancel a manual check.
        connectionTestScope.coroutineContext.cancelChildren()
        connectionTestScope.launch {
            ensureActive()
            val checkStarted = android.os.SystemClock.elapsedRealtime()
            // The same budget every other profile's probe gets; a tunnel still scanning past it is reported, not waited for.
            if (currentAether != null && !AetherCoreManager.awaitListening(AetherDelayTester.TEST_BUDGET_MS)) {
                val reason = if (AetherCoreManager.isRunning) R.string.aether_core_connecting else R.string.aether_core_stopped
                val stalled = ConnectionTestResult(delayMillis = -1L, errorMessage = service.getString(reason))
                ensureActive()
                recordConnectionDiagnostic(ConnectionDiagnosticEvent.MANUAL_DELAY_CORE_NOT_READY, android.os.SystemClock.elapsedRealtime() - checkStarted)
                withContext(Dispatchers.Main.immediate) {
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_RESULT, stalled, requestId)
                }
                return@launch
            }

            val exitLookup = async(Dispatchers.IO) { SpeedtestManager.getRemoteIPInfo() }
            var time = -1L
            var errorStr = ""

            ensureActive()
            val probeStarted = android.os.SystemClock.elapsedRealtime()
            try {
                time = coreController.measureDelay(SettingsManager.getDelayTestUrl())
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "StartCore-Manager: Failed to measure delay", e)
                errorStr = e.message?.substringAfter("\":").orEmpty()
            }

            ensureActive()
            recordConnectionDiagnostic(
                if (time >= 0L) ConnectionDiagnosticEvent.MANUAL_DELAY_SUCCEEDED else ConnectionDiagnosticEvent.MANUAL_DELAY_FAILED,
                android.os.SystemClock.elapsedRealtime() - probeStarted,
            )
            val endpoint = exitLookup.await()
            val result = ConnectionTestResult(
                delayMillis = time,
                errorMessage = if (time >= 0) "" else errorStr,
                country = endpoint?.country,
                ipAddress = endpoint?.ipAddress,
            )
            withContext(Dispatchers.Main.immediate) {
                if (isRunning()) {
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_RESULT, result, requestId)
                } else {
                    MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_CANCEL, "", requestId)
                }
            }
        }.invokeOnCompletion { cause ->
            if (cause is CancellationException) {
                MessageHelper.sendMsg2UI(service, AppConfig.MSG_MEASURE_DELAY_CANCEL, "", requestId)
            }
        }
    }

    /**
     * Gets the current service instance.
     * @return The current service instance, or null if not available.
     */
    private fun getService(): Service? {
        return serviceControl?.get()?.getService()
    }

    /**
     * Core callback handler implementation for handling V2Ray core events.
     * Handles startup, shutdown, socket protection, and status emission.
     */
    private class CoreCallback : CoreCallbackHandler {
        /**
         * Called when V2Ray core starts up.
         * @return 0 for success, any other value for failure.
         */
        override fun startup(): Long {
            LogUtil.i(AppConfig.TAG, "StartCore-Manager: CoreCallback startup")
            return 0
        }

        /**
         * Called when V2Ray core shuts down.
         * @return 0 for success, any other value for failure.
         */
        override fun shutdown(): Long {
            LogUtil.i(AppConfig.TAG, "StartCore-Manager: CoreCallback shutdown")
            return 0
        }

        /**
         * Called when V2Ray core emits status information.
         * @param l Status code.
         * @param s Status message.
         * @return Always returns 0.
         */
        override fun onEmitStatus(l: Long, s: String?): Long {
            LogUtil.i(AppConfig.TAG, "StartCore-Manager: CoreCallback onEmitStatus $s")
            return 0
        }
    }

    /**
     * Process finder implementation for Xray core.
     * Uses ConnectivityManager to find the owning UID of a connection based on network parameters.
     */
    internal class XrayProcessFinder(context: Context) : ProcessFinder {
        private val cm: ConnectivityManager? = context.getSystemService(ConnectivityManager::class.java)

        override fun findProcessByConnection(network: String, srcIP: String, srcPort: Long, destIP: String, destPort: Long): Long {
            // Ownership lookup is public from API 29. Report unknown on older devices
            // rather than invoking a platform method they don't have.
            if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q || cm == null) return -1L
            val proto = when (network) {
                "tcp" -> OsConstants.IPPROTO_TCP
                "udp" -> OsConstants.IPPROTO_UDP
                else -> return -1L
            }

            if (destIP.isBlank() || destPort == 0L) return -1L

            return try {
                cm.getConnectionOwnerUid(
                    proto,
                    InetSocketAddress(srcIP, srcPort.toInt()),
                    InetSocketAddress(destIP, destPort.toInt())
                ).toLong()
            } catch (_: Exception) {
                -1L
            }
        }
    }

    /**
     * Broadcast receiver for handling messages sent to the service.
     * Handles registration, service control, and screen events.
     */
    private class ReceiveMessageHandler : BroadcastReceiver() {
        /**
         * Handles received broadcast messages.
         * Processes service control messages and screen state changes.
         * @param ctx The context in which the receiver is running.
         * @param intent The intent being received.
         */
        override fun onReceive(ctx: Context?, intent: Intent?) {
            val serviceControl = serviceControl?.get() ?: return
            when (intent?.getIntExtra("key", 0)) {
                AppConfig.MSG_REGISTER_CLIENT -> {
                    // A client that gets no acknowledgement takes the service for gone: the daemon
                    // cannot report its own death, so silence is the only sign of it.
                    if (isOrderedBroadcast) resultCode = Activity.RESULT_OK
                    if (isServiceRunning()) {
                        MessageHelper.sendMsg2UI(serviceControl.getService(), AppConfig.MSG_STATE_RUNNING, "")
                        NotificationManager.publishTrafficSnapshot()
                        if (isStarting) {
                            val service = serviceControl.getService()
                            MessageHelper.sendMsg2UI(service, AppConfig.MSG_STATE_CONNECTING, service.getString(R.string.toast_services_start))
                        } else if (isAetherWarmingUp()) {
                            val service = serviceControl.getService()
                            MessageHelper.sendMsg2UI(
                                service,
                                AppConfig.MSG_STATE_CONNECTING,
                                service.getString(R.string.aether_core_connecting)
                            )
                        }
                    } else {
                        MessageHelper.sendMsg2UI(serviceControl.getService(), AppConfig.MSG_STATE_NOT_RUNNING, "")
                    }
                }

                AppConfig.MSG_UNREGISTER_CLIENT -> {
                    // nothing to do
                }

                AppConfig.MSG_STATE_START -> {
                    // nothing to do
                }

                AppConfig.MSG_STATE_STOP -> {
                    val requestVersion = intent.getStringExtra("content").orEmpty()
                    if (requestVersion.isNotEmpty() && !LauncherManager.isConnectionRequestCurrent(requestVersion)) return
                    if (requestVersion.isEmpty()) LauncherManager.cancelPendingConnectionRequests()
                    LogUtil.i(AppConfig.TAG, "StartCore-Manager: Stop service")
                    serviceControl.stopService()
                }

                AppConfig.MSG_STATE_RESTART -> {
                    LogUtil.i(AppConfig.TAG, "StartCore-Manager: Restart service")
                    // The UI and daemon run in separate processes, so acknowledge the active
                    // daemon before stopping it instead of relying on possibly stale UI state.
                    if (isOrderedBroadcast) resultCode = Activity.RESULT_OK

                    val requestVersion = intent.getStringExtra("content") ?: LauncherManager.connectionRequestVersion()
                    if (!LauncherManager.isConnectionRequestCurrent(requestVersion)) return

                    pendingRestarts[serviceControl.getService()] = requestVersion
                    serviceControl.stopService()

                }

                AppConfig.MSG_MODULE_RUNTIME_REQUEST, AppConfig.MSG_MODULE_CHECK_HISTORY_CLEAR -> {
                    val nonce = intent.getStringExtra("content").orEmpty()
                    if (!AndroidModuleStatus514.nonce(nonce)) return
                    if (intent.getIntExtra("key", 0) == AppConfig.MSG_MODULE_CHECK_HISTORY_CLEAR) {
                        moduleLifecycle.clearCheckHistory()
                    }
                    val payload = AndroidModuleStatus514.encode(moduleLifecycle.snapshot())
                    MessageHelper.sendMsg2UI(serviceControl.getService(), AppConfig.MSG_MODULE_RUNTIME_RESPONSE, payload, nonce)
                }

                AppConfig.MSG_MEASURE_DELAY -> {
                    if (isOrderedBroadcast) resultCode = Activity.RESULT_OK
                    measureV2rayDelay(intent.getStringExtra("content").orEmpty())
                }
            }

            when (intent?.action) {
                Intent.ACTION_SCREEN_OFF -> {
                    LogUtil.i(AppConfig.TAG, "StartCore-Manager: Screen off")
                    NotificationManager.stopSpeedNotification()
                }

                Intent.ACTION_SCREEN_ON -> {
                    LogUtil.i(AppConfig.TAG, "StartCore-Manager: Screen on")
                    NotificationManager.startSpeedNotification()
                }
            }
        }
    }
}
