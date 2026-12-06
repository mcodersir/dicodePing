package com.v2ray.ang.core

import com.google.gson.JsonObject
import com.google.gson.JsonParser

/** Daemon-owned observation. No config, account, endpoint or preference is stored in history. */
internal class AndroidModuleLifecycle514(private val clockMs: () -> Long) {
    data class Evidence(
        val scope: AndroidManagedModules.Scope,
        val appliedModuleValues: AndroidManagedModules.Values,
    )

    enum class Phase { Waiting, Disabled, Running, Unsupported, Failed, Finished }
    enum class Reason {
        AwaitingCore, NotRequested, Activated, ModeUnavailable, RouteUnavailable, AwaitingOptIn,
        MandatoryRule, Verified, ProbeFailed, Superseded, Throttled, LaunchFailed, NextConnection,
    }

    data class State(val moduleId: String, val phase: Phase, val reason: Reason, val effective: Boolean,
                     val desired: Boolean?)
    data class Outcome(val sequence: Long, val reason: Reason, val durationMs: Long?)
    data class Statistics(val completed: Int, val failed: Int, val cancelled: Int, val throttled: Int,
                          val successfulMeanMs: Long?)
    class Ticket internal constructor(val sequence: Long, internal val generation: String)
    private data class Active(val generation: String, val sequence: Long, var evidence: Evidence? = null,
                              var diagnosticPort: Int? = null, var ready: Boolean = false, var claimed: Boolean = false,
                              var diagnostic: State? = null, var failed: Boolean = false)

    private var active: Active? = null
    private var sequence = 0L
    private var lastProbe: Long? = null
    private val bounded = ArrayDeque<Outcome>()

    @Synchronized fun begin(generation: String) {
        active = Active(generation, ++sequence)
    }

    @Synchronized fun configure(generation: String, evidence: Evidence?, diagnosticPort: Int?) {
        val slot = active?.takeIf { it.generation == generation } ?: return
        if (slot.ready) return
        slot.evidence = evidence
        slot.diagnosticPort = diagnosticPort
    }

    /** Returns whether the ready event may carry a one-shot check token. */
    @Synchronized fun ready(generation: String): Boolean {
        val slot = active?.takeIf { it.generation == generation && !it.failed } ?: return false
        slot.ready = true
        // Observe structural support without requiring a parsed listener until the user opted in.
        if (!supported(slot, DiagnosticId, diagnostic = true)) {
            slot.diagnostic = State(DiagnosticId, Phase.Unsupported, Reason.RouteUnavailable, false, null)
            return false
        }
        // Consent must have existed when this route was prepared. A setting enabled after
        // READY may be saved for another connection but cannot authorize this old event.
        if (slot.evidence?.appliedModuleValues?.postConnectCheck != true) {
            slot.diagnostic = State(DiagnosticId, Phase.Disabled, Reason.NotRequested, false, false)
            return false
        }
        if (slot.diagnosticPort == null) {
            slot.diagnostic = State(DiagnosticId, Phase.Unsupported, Reason.RouteUnavailable, false, true)
            return false
        }
        return !slot.claimed
    }

    @Synchronized fun claim(generation: String): Ticket? {
        val slot = active?.takeIf { it.generation == generation && it.ready && !it.claimed &&
            it.evidence?.appliedModuleValues?.postConnectCheck == true &&
            supported(it, DiagnosticId, diagnostic = it.diagnosticPort != null)
        } ?: return null
        slot.claimed = true
        return Ticket(slot.sequence, generation)
    }

    /** Called only after an off-UI recheck of explicit opt-in. Consumes the single lease for this generation. */
    @Synchronized fun start(ticket: Ticket, enabled: Boolean): Int? {
        val slot = current(ticket)?.takeIf { it.diagnostic == null } ?: return null
        if (!enabled) {
            slot.diagnostic = State(DiagnosticId, Phase.Disabled, Reason.NotRequested, false, false)
            return null
        }
        val now = clockMs()
        if (lastProbe?.let { now - it >= 0L && now - it < MinIntervalMs } == true) {
            slot.diagnostic = State(DiagnosticId, Phase.Waiting, Reason.Throttled, false, true)
            record(slot.sequence, Reason.Throttled)
            return null
        }
        val port = slot.diagnosticPort ?: return null
        lastProbe = now
        slot.diagnostic = State(DiagnosticId, Phase.Running, Reason.Activated, true, true)
        return port
    }

    @Synchronized fun isCurrent(ticket: Ticket): Boolean = current(ticket) != null

    @Synchronized fun finish(ticket: Ticket, reason: Reason, durationMs: Long? = null): Boolean {
        require(reason in setOf(Reason.Verified, Reason.ProbeFailed, Reason.Superseded))
        val slot = current(ticket)?.takeIf { it.diagnostic?.phase == Phase.Running } ?: return false
        val phase = when (reason) {
            Reason.Verified -> Phase.Finished
            Reason.ProbeFailed -> Phase.Failed
            else -> Phase.Waiting
        }
        slot.diagnostic = State(DiagnosticId, phase, reason, false, true)
        record(slot.sequence, reason, durationMs)
        return true
    }

    @Synchronized fun launchFailed(generation: String) {
        val slot = active?.takeIf { it.generation == generation && !it.failed } ?: return
        slot.failed = true
        slot.ready = false
        slot.evidence = null
        slot.diagnosticPort = null
        record(slot.sequence, Reason.LaunchFailed)
    }

    @Synchronized fun invalidate(expected: String? = null) {
        if (expected == null || active?.generation == expected) active = null
    }

    @Synchronized fun snapshot(): AndroidModuleStatus514.Snapshot =
        AndroidModuleStatus514.Snapshot(states(), statistics())

    @Synchronized fun history(): List<Outcome> = bounded.toList()

    @Synchronized fun statistics(): Statistics {
        fun count(reason: Reason) = bounded.count { it.reason == reason }
        val durations = bounded.filter { it.reason == Reason.Verified }.mapNotNull { it.durationMs }
        return Statistics(count(Reason.Verified), count(Reason.ProbeFailed), count(Reason.Superseded),
            count(Reason.Throttled), durations.takeIf { it.isNotEmpty() }?.let { it.sum() / it.size })
    }

    @Synchronized fun states(desiredNow: AndroidManagedModules.Values? = null): List<State> {
        val slot = active
        return Definitions.map { (id, module) ->
            val evidence = slot?.evidence
            val applied = evidence?.appliedModuleValues?.get(module)
            val wanted = desiredNow?.get(module) ?: applied
            when {
                slot == null -> State(id, Phase.Disabled, Reason.AwaitingCore, false, null)
                slot.failed -> State(id, Phase.Failed, Reason.LaunchFailed, false, wanted)
                !slot.ready -> State(id, Phase.Waiting, Reason.AwaitingCore, false, wanted)
                module == AndroidManagedModules.Module.PostConnectCheck -> slot.diagnostic
                    ?: if (supported(slot, id, diagnostic = slot.diagnosticPort != null)) {
                        State(id, Phase.Waiting, Reason.AwaitingOptIn, false, wanted)
                    } else State(id, Phase.Unsupported, Reason.RouteUnavailable, false, wanted)
                evidence?.scope?.mode !in setOf(AndroidManagedModules.Mode.Vpn, AndroidManagedModules.Mode.ProxyOnly) ->
                    State(id, Phase.Unsupported, if (evidence == null) Reason.RouteUnavailable else Reason.ModeUnavailable, false, wanted)
                !supported(slot, id) -> State(id, Phase.Unsupported, Reason.RouteUnavailable, false, wanted)
                AndroidManagedModules.capability(checkNotNull(evidence).scope, module) ==
                    AndroidManagedModules.Outcome.AlreadyEnforced -> State(id, Phase.Running, Reason.MandatoryRule, true, wanted)
                desiredNow != null && wanted != applied ->
                    State(id, Phase.Waiting, Reason.NextConnection, applied == true, wanted)
                applied == true -> State(id, Phase.Running, Reason.Activated, true, true)
                else -> State(id, Phase.Disabled, Reason.NotRequested, false, wanted)
            }
        }
    }

    private fun current(ticket: Ticket): Active? = active?.takeIf {
        it.generation == ticket.generation && it.sequence == ticket.sequence && it.ready && it.claimed
    }

    private fun record(sequence: Long, reason: Reason, durationMs: Long? = null) {
        if (bounded.size == ModuleCatalogData514.DecisionHistoryMax) bounded.removeFirst()
        bounded.addLast(Outcome(sequence, reason,
            durationMs?.takeIf { it in 0..(ModuleCatalogData514.HealthTimeoutSeconds * 1_000L) }))
    }

    private fun supported(slot: Active, id: String, diagnostic: Boolean = false): Boolean {
        val scope = slot.evidence?.scope ?: return false
        val mode = when (scope.mode) {
            AndroidManagedModules.Mode.Vpn -> "tun"
            AndroidManagedModules.Mode.ProxyOnly -> "proxy_only"
            else -> return false
        }
        val ownership = when (scope.path) {
            AndroidManagedModules.PathKind.GeneratedXray -> "generated"
            AndroidManagedModules.PathKind.ManagedFoxBridge -> "managed_fox_bridge"
            else -> return false
        }
        if (id == DiagnosticId && !diagnostic) return false
        if (id != DiagnosticId && !scope.blockRouteAvailable) return false
        return supportsAndroid(id, mode, ownership)
    }

    companion object {
        private const val DiagnosticId = "connection_route_check"
        private val Definitions = listOf(
            "ad_block" to AndroidManagedModules.Module.Ads, "anti_tracking" to AndroidManagedModules.Module.Trackers,
            "udp_443_block" to AndroidManagedModules.Module.Udp443, DiagnosticId to AndroidManagedModules.Module.PostConnectCheck,
        )
        private val MinIntervalMs = ModuleCatalogData514.MinProbeIntervalSeconds * 1_000L
        private val catalog by lazy {
            JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject.getAsJsonArray("modules")
                .map { it.asJsonObject }.associateBy { it.get("id").asString }
        }

        private fun supportsAndroid(id: String, mode: String, ownership: String): Boolean {
            fun matches(row: JsonObject, key: String, value: String): Boolean =
                row.get(key)?.let { it.isJsonNull || it.asJsonArray.any { item -> item.asString == value } } == true
            return runCatching {
                catalog[id]?.getAsJsonArray("support")?.any {
                    val row = it.asJsonObject
                    row.get("result").asString == "code_backed" && matches(row, "platform", "android") &&
                        matches(row, "mode", mode) && matches(row, "ownership", ownership) && matches(row, "core", "xray")
                } == true
            }.getOrDefault(false)
        }
    }
}
