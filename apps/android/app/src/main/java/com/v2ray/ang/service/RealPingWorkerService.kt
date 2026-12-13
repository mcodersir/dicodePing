package com.v2ray.ang.service

import android.content.Context
import com.v2ray.ang.core.AetherDelayTester
import com.v2ray.ang.core.CoreConfigContextBuilder
import com.v2ray.ang.core.CoreConfigManager
import com.v2ray.ang.core.CoreNativeManager
import com.v2ray.ang.dto.RealPingEvent
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.extension.isComplexType
import com.v2ray.ang.extension.isNotNullEmpty
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.handler.SpeedtestManager
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineName
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.joinAll
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.util.UUID
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

internal object RealPingExecutionLimiter {
    private val customConfigMutex = Mutex()
    val locationMutex = Mutex()

    suspend fun <T> run(configType: EConfigType, block: () -> T): T {
        // Custom profiles bypass speed-test trimming and start complete Xray configs.
        // Parallel teardown can abort the native probe process, so serialize their
        // JNI measurements globally across batches.
        return if (configType == EConfigType.CUSTOM) {
            customConfigMutex.withLock { block() }
        } else {
            block()
        }
    }
}

/**
 * Worker that runs a batch of real-ping tests independently.
 * Each batch owns its own CoroutineScope/dispatcher and can be cancelled separately.
 */
class RealPingWorkerService(
    private val context: Context,
    private val guids: List<String>,
    private val onlyTcp: Boolean = false,
    private val locationOnly: Boolean = false,
    private val sanctionsOnly: Boolean = false,
    private val batch: String = UUID.randomUUID().toString(),
    private val onEvent: (RealPingEvent) -> Unit = {}
) {
    private val helpers = java.util.concurrent.ConcurrentHashMap.newKeySet<AutoCloseable>()
    private val job = SupervisorJob()
    private val concurrency = SettingsManager.getRealPingConcurrency()
    private val dispatcher = Executors.newFixedThreadPool(if (onlyTcp) concurrency * 2 else concurrency).asCoroutineDispatcher()
    private val scope = CoroutineScope(job + dispatcher + CoroutineName("RealPingBatchWorker"))

    // Names the measurements of this batch in the native core, so that cancel() ends them and no other batch's

    private val runningCount = AtomicInteger(0)
    private val totalCount = AtomicInteger(0)
    private val completedCount = AtomicInteger(0)

    fun start() {
        val jobs = guids.map { guid ->
            totalCount.incrementAndGet()
            scope.launch {
                runningCount.incrementAndGet()
                try {
                    val sanctions = if (sanctionsOnly) startSanctionsCheck(guid) else null
                    val result = if (locationOnly || sanctionsOnly) -1L else if (onlyTcp && !isFoxProfile(guid)) startTcping(guid) else startRealPing(guid)
                    val location = if (locationOnly) startLocationInfo(guid) else null
                    if (scope.isActive) {
                        onEvent(RealPingEvent.Result(guid, result, location?.country, location?.ipAddress, sanctions?.first, sanctions?.second ?: 0, sanctions?.third ?: 0))
                    }
                } catch (cancelled: CancellationException) {
                    throw cancelled
                } catch (error: Throwable) {
                    com.v2ray.ang.util.LogUtil.e(com.v2ray.ang.AppConfig.TAG, "Profile probe failed", error)
                    if (scope.isActive) onEvent(RealPingEvent.Result(guid, -1))
                } finally {
                    val count = completedCount.incrementAndGet()
                    runningCount.decrementAndGet()
                    if (scope.isActive) {
                        onEvent(RealPingEvent.Progress("\u2066$count / ${guids.size}\u2069"))
                    }
                }
            }
        }

        scope.launch {
            try {
                joinAll(*jobs.toTypedArray())
                if (isActive) {
                    onEvent(RealPingEvent.Finish("0"))
                }
            } catch (_: CancellationException) {
                // If cancelled, don't send finish event to avoid confusion
            } finally {
                close()
            }
        }
    }

    fun cancel() {
        job.cancel()
        // A measurement blocks its thread in the native core, where a cancelled coroutine does not reach it. The
        // native call runs on a thread of its own: cancel() is often called on the main thread of a service.
        thread(name = "RealPingCancel") { CoreNativeManager.cancelOutboundDelays(batch); helpers.forEach { runCatching { it.close() } } }
    }

    internal fun disposeProbe() = close()

    private fun close() {
        helpers.clear()
        try {
            dispatcher.close()
        } catch (_: Throwable) {
            // ignore
        }
    }

    private suspend fun startLocationInfo(guid: String): SpeedtestManager.RemoteEndpointInfo? =
        RealPingExecutionLimiter.locationMutex.withLock {
            scope.ensureActive()
            val profile = MmkvManager.decodeServerConfig(guid) ?: return@withLock null
            val result = CoreConfigManager.getV2rayConfig4Speedtest(context, guid)
            if (!result.status) return@withLock null
            result.singBoxConfig?.let { nativeConfig ->
                return@withLock com.v2ray.ang.core.SingBoxProcess(context).use { helper ->
                    helpers.add(helper); scope.ensureActive()
                    helper.start(nativeConfig, result.singBoxPort); scope.ensureActive()
                    SpeedtestManager.getProxyLocationInfo(result.singBoxPort)
                }
            }
            result.foxAccountId?.let { id ->
                return@withLock com.v2ray.ang.core.FoxProcess(context).use { helper ->
                    helpers.add(helper); scope.ensureActive()
                    val port = helper.start(id, result.foxCountry, result.foxPort); scope.ensureActive()
                    SpeedtestManager.getProxyLocationInfo(port)
                }
            }

            if (profile.configType == EConfigType.AETHER && !CoreConfigContextBuilder.isChained(profile)) {
                var location: SpeedtestManager.RemoteEndpointInfo? = null
                AetherDelayTester.measureVia(context, guid, com.v2ray.ang.core.AetherCore.of(profile)) { port, _ ->
                    location = SpeedtestManager.getProxyLocationInfo(port)
                    if (location == null) -1 else 1
                }
                return@withLock location
            }
            // openExit adds a temporary inbound/outbound owned by this probe, while
            // preserving the active VPN. It rejects a conflicting exit owner.
            fun queryExit(): SpeedtestManager.RemoteEndpointInfo? {
                val json = com.google.gson.JsonParser.parseString(result.content).asJsonObject
                val proxy = json.getAsJsonArray("outbounds")?.firstOrNull {
                    it.asJsonObject.get("tag")?.asString == "proxy"
                }?.asJsonObject ?: return null
                proxy.addProperty("tag", "exit-node")
                val port = CoreNativeManager.openExit(context, json.toString())
                if (port <= 0) return null
                return try { scope.ensureActive(); SpeedtestManager.getProxyLocationInfo(port) }
                finally { CoreNativeManager.closeExit() }
            }
            val aetherCore = result.aetherCore
            if (aetherCore != null) {
                var location: SpeedtestManager.RemoteEndpointInfo? = null
                AetherDelayTester.measureVia(context, guid, aetherCore, result.content) { _, _ ->
                    location = queryExit(); if (location == null) -1 else 1
                }
                location
            } else queryExit()
        }

    internal suspend fun startRealPing(guid: String): Long {
        val retFailure = -1L

        val config = MmkvManager.decodeServerConfig(guid) ?: return retFailure
        // An Aether profile is measured through its core alone, unless its subscription chains it with
        // other hops: then it is measured as the chain it runs in, as every chained profile is.
        if (config.configType == EConfigType.AETHER && !CoreConfigContextBuilder.isChained(config)) {
            return AetherDelayTester.measure(context, guid, config, SettingsManager.getDelayTestUrl())
        }

        val configResult = CoreConfigManager.getV2rayConfig4Speedtest(context, guid)
        if (!configResult.status) {
            return retFailure
        }
        configResult.singBoxConfig?.let { nativeConfig ->
            return RealPingExecutionLimiter.run(config.configType) {
                com.v2ray.ang.core.SingBoxProcess(context).use { helper ->
                    helpers.add(helper); scope.ensureActive()
                    helper.start(nativeConfig, configResult.singBoxPort); scope.ensureActive()
                    AetherDelayTester.requestDelay(configResult.singBoxPort, SettingsManager.getDelayTestUrl())
                }
            }
        }
        configResult.foxAccountId?.let { id ->
            return RealPingExecutionLimiter.run(config.configType) {
                com.v2ray.ang.core.FoxProcess(context).use { helper ->
                    helpers.add(helper); scope.ensureActive()
                    val port = helper.start(id, configResult.foxCountry, configResult.foxPort)
                    helper.measure(port, SettingsManager.getDelayTestUrl())
                }
            }
        }

        val aether = configResult.aetherCore
        if (aether != null) {
            // The configuration reaches the internet through an Aether outbound, so it is measured behind
            // that core: the live session, or a test tunnel on the same port, which its Aether outbounds
            // dial either way, and which dials out through a hop of the chain, as the session's would.
            // Its own server is not probed: it is only reachable through that core.
            return AetherDelayTester.measureVia(context, guid, aether, configResult.content) { _, _ ->
                RealPingExecutionLimiter.run(config.configType) {
                    CoreNativeManager.measureOutboundDelay(configResult.content, SettingsManager.getDelayTestUrl(), batch)
                }
            }
        }
        // A direct TCP preflight is not the route under test. It rejects valid
        // chains, remote DNS and slow handshakes before the actual core can try.

        return RealPingExecutionLimiter.run(config.configType) {
            measureConfiguration(config.configType, configResult.content, SettingsManager.getDelayTestUrl())
        }
    }

    private fun measureConfiguration(type: EConfigType, content: String, url: String): Long {
        if (type != EConfigType.CUSTOM) return CoreNativeManager.measureOutboundDelay(content, url, batch)
        return try {
            com.v2ray.ang.core.CustomXrayProbe().use { probe ->
                helpers.add(probe)
                try { scope.ensureActive(); probe.measure(content, url) }
                finally { helpers.remove(probe) }
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (error: Throwable) {
            com.v2ray.ang.util.LogUtil.e(com.v2ray.ang.AppConfig.TAG, "Custom profile probe failed", error)
            -1L
        }
    }

    private suspend fun startSanctionsCheck(guid: String): Triple<Boolean, Int, Int> {
        val config = MmkvManager.decodeServerConfig(guid) ?: return Triple(false, 0, 0)
        val total = SANCTIONS_SERVICES.size
        var passed = 0
        var strictFailed = false

        fun runBatch(measureUrl: (String) -> Long) {
            SANCTIONS_SERVICES.forEach { service ->
                job.ensureActive()
                val delay = runCatching { measureUrl(service.url) }.getOrDefault(-1L)
                if (delay >= 0L) {
                    passed++
                } else if (service.strict) {
                    strictFailed = true
                }
            }
        }

        if (config.configType == EConfigType.AETHER && !com.v2ray.ang.core.CoreConfigContextBuilder.isChained(config)) {
            val aether = com.v2ray.ang.core.AetherCore.of(config)
            AetherDelayTester.measureVia(context, guid, aether) { port, _ ->
                SANCTIONS_SERVICES.forEach { service ->
                    if (!scope.isActive) return@measureVia -1L
                    val delay = runCatching { AetherDelayTester.requestDelay(port, service.url) }.getOrDefault(-1L)
                    if (delay >= 0L) passed++ else if (service.strict) strictFailed = true
                }
                if (passed > 0) 1L else -1L
            }
        } else {
            val configResult = CoreConfigManager.getV2rayConfig4Speedtest(context, guid)
            if (!configResult.status) return Triple(false, 0, total)
            val singBoxConfig = configResult.singBoxConfig
            val foxAccountId = configResult.foxAccountId
            val aetherCore = configResult.aetherCore
            when {
                singBoxConfig != null -> {
                    RealPingExecutionLimiter.run(config.configType) {
                        com.v2ray.ang.core.SingBoxProcess(context).use { helper ->
                            helpers.add(helper); scope.ensureActive()
                            helper.start(singBoxConfig, configResult.singBoxPort); scope.ensureActive()
                            runBatch { url -> AetherDelayTester.requestDelay(configResult.singBoxPort, url) }
                        }
                    }
                }
                foxAccountId != null -> {
                    RealPingExecutionLimiter.run(config.configType) {
                        com.v2ray.ang.core.FoxProcess(context).use { helper ->
                            helpers.add(helper); scope.ensureActive()
                            val port = helper.start(foxAccountId, configResult.foxCountry, configResult.foxPort)
                            runBatch { url -> helper.measure(port, url) }
                        }
                    }
                }
                aetherCore != null -> {
                    AetherDelayTester.measureVia(context, guid, aetherCore, configResult.content) { _, _ ->
                        SANCTIONS_SERVICES.forEach { service ->
                            if (!scope.isActive) return@measureVia -1L
                            val delay = runCatching {
                                CoreNativeManager.measureOutboundDelay(configResult.content, service.url, batch)
                            }.getOrDefault(-1L)
                            if (delay >= 0L) passed++ else if (service.strict) strictFailed = true
                        }
                        if (passed > 0) 1L else -1L
                    }
                }
                else -> {
                    val limiterType = if (config.configType == EConfigType.CUSTOM) EConfigType.VLESS else config.configType
                    RealPingExecutionLimiter.run(limiterType) {
                        runBatch { url -> measureConfiguration(config.configType, configResult.content, url) }
                    }
                }
            }
        }
        // Strict services are the most reliable sanctions indicators; the overall
        // pass ratio must also clear two thirds for an accessible verdict.
        val accessible = !strictFailed && passed * 3 >= total * 2
        return Triple(accessible, passed, total)
    }

    private companion object {
        data class SanctionService(val name: String, val url: String, val strict: Boolean)

        val SANCTIONS_SERVICES = listOf(
            SanctionService("Gemini", "https://gemini.google.com/", true),
            SanctionService("Google AI Studio", "https://aistudio.google.com/", true),
            SanctionService("ChatGPT", "https://chatgpt.com/", true),
            SanctionService("OpenAI API", "https://api.openai.com/", true),
            SanctionService("Docker Hub", "https://hub.docker.com/", true),
            SanctionService("YouTube", "https://www.youtube.com/", false),
            SanctionService("YouTube Studio", "https://studio.youtube.com/", false),
            SanctionService("Netflix", "https://www.netflix.com/", false),
            SanctionService("Spotify", "https://open.spotify.com/", false),
            SanctionService("Telegram Web", "https://web.telegram.org/k/", false),
            SanctionService("GitHub", "https://github.com/", false),
            SanctionService("Hugging Face", "https://huggingface.co/", false),
            SanctionService("Steam", "https://store.steampowered.com/", false),
            SanctionService("Figma", "https://www.figma.com/", false),
            SanctionService("Notion", "https://www.notion.so/", false),
            SanctionService("Medium", "https://medium.com/", false),
            SanctionService("Wikipedia", "https://www.wikipedia.org/", false),
            SanctionService("JetBrains", "https://www.jetbrains.com/", false)
        )
    }

    private fun isFoxProfile(guid: String): Boolean =
        com.v2ray.ang.core.FoxAccounts.resolveProfile(context, MmkvManager.decodeServerConfig(guid)) != null ||
            MmkvManager.decodeServerRaw(guid)?.let { com.v2ray.ang.core.FoxAccounts.profile(it) } != null

    private fun startTcping(guid: String): Long {
        val retFailure = -1L

        val config = MmkvManager.decodeServerConfig(guid) ?: return retFailure
        if (config.configType == EConfigType.AETHER) {
            return AetherDelayTester.reachability(config)
        }
        if (!config.configType.isComplexType()
            && config.configType != EConfigType.HYSTERIA2
            && config.configType != EConfigType.WIREGUARD
            && config.alpn?.split(',')?.all { it.trim().startsWith("h3") } != true
            && config.server.isNotNullEmpty()
            && config.serverPort?.toIntOrNull() != null
        ) {
            val url = config.server.orEmpty()
            val port = config.serverPort.orEmpty().toInt()
            val tcpTime = SpeedtestManager.socketConnectTime(url, port, 1000)

            return tcpTime
        }

        return retFailure
    }
}

/** Pool and main-list probes share the same chain-aware implementation. */
internal object RealPingProbe {
    suspend fun measure(context: Context, guid: String, batch: String = java.util.UUID.randomUUID().toString()): Long =
        RealPingWorkerService(context, emptyList(), batch = batch).let { worker -> try { worker.startRealPing(guid) } finally { worker.cancel(); worker.disposeProbe() } }
}
