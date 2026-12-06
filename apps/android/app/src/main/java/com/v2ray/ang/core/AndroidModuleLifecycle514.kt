package com.v2ray.ang.core

import com.v2ray.ang.service.AppliedVpnSplitTunnel

/** Daemon-owned observation. No config, account, endpoint or preference is stored in history. */
internal class AndroidModuleLifecycle514(private val clockMs: () -> Long) {
    data class Evidence(
        val scope: AndroidManagedModules.Scope,
        val appliedModuleValues: AndroidManagedModules.Values,
        val requestedModuleValues: AndroidManagedModules.Values = appliedModuleValues,
        val omittedDomainRules: Set<AndroidManagedModules.Module> = emptySet(),
    ) {
        companion object {
            fun from(scope: AndroidManagedModules.Scope, requested: AndroidManagedModules.Values): Evidence =
                Evidence(scope, AndroidManagedModules.effectiveModuleValues(scope, requested), requested)

            fun forGeneratedXray(
                scope: AndroidManagedModules.Scope, requested: AndroidManagedModules.Values, domains: List<String>,
            ): Evidence {
                val eligible = from(scope, requested)
                return if (ModuleDomainExceptions514.isQualifiedScope(scope)) eligible.withInsertedDomains(domains) else eligible
            }

            fun forManagedFoxBridge(
                scope: AndroidManagedModules.Scope, requested: AndroidManagedModules.Values,
                copy: ConnectionAdBlock.BridgeCopy?,
            ): Evidence {
                val eligible = from(scope, requested)
                return eligible.withInsertedDomains(copy?.insertedDomains.orEmpty()
                    .takeIf { scope.path == AndroidManagedModules.PathKind.ManagedFoxBridge }.orEmpty())
            }

            private fun Evidence.withInsertedDomains(domains: List<String>): Evidence {
                val ads = appliedModuleValues.ads && ConnectionAdBlock.adFamilies.any { "domain:$it" in domains }
                val trackers = appliedModuleValues.trackers &&
                    ConnectionAdBlock.trackerFamilies.any { "domain:$it" in domains }
                val omitted = buildSet {
                    if (appliedModuleValues.ads && !ads) add(AndroidManagedModules.Module.Ads)
                    if (appliedModuleValues.trackers && !trackers) add(AndroidManagedModules.Module.Trackers)
                }
                return copy(appliedModuleValues = appliedModuleValues.copy(ads = ads, trackers = trackers),
                    omittedDomainRules = omitted)
            }
        }
    }

    enum class Phase { Waiting, Disabled, Running, Unsupported, Failed, Finished }
    enum class Reason {
        AwaitingCore, NotRequested, Activated, ModeUnavailable, RouteUnavailable, AwaitingOptIn,
        MandatoryRule, Verified, ProbeFailed, Superseded, Throttled, LaunchFailed, NextConnection, DomainRuleNotIncluded, PowerSaver,
    }

    data class State(val moduleId: String, val phase: Phase, val reason: Reason, val effective: Boolean,
                     val desired: Boolean?)
    data class Outcome(val sequence: Long, val reason: Reason, val wallDurationMs: Long?,
                       val check: AndroidModuleStatus514.Check?)
    data class Statistics(val completed: Int, val failed: Int, val cancelled: Int, val throttled: Int)
    class Ticket internal constructor(val sequence: Long, internal val generation: String)
    private data class Active(val generation: String, val sequence: Long, var evidence: Evidence? = null,
                              var diagnosticPort: Int? = null, var ready: Boolean = false, var claimed: Boolean = false,
                              var diagnostic: State? = null, var failed: Boolean = false,
                              var probeHistoryRevision: Long = 0L)

    private var active: Active? = null
    private var sequence = 0L
    private var lastProbe: Long? = null
    private var historyRevision = 0L
    private val bounded = ArrayDeque<Outcome>()

    @Synchronized fun begin(generation: String) {
        active = Active(generation, ++sequence)
    }

    @Synchronized fun configure(generation: String, evidence: Evidence?, diagnosticPort: Int?) {
        val slot = active?.takeIf { it.generation == generation } ?: return
        if (slot.ready) return
        slot.evidence = evidence?.let {
            val scope = it.scope.copy(diagnosticPathAvailable = diagnosticPort != null)
            it.copy(scope = scope, appliedModuleValues = it.appliedModuleValues.copy(
                postConnectCheck = it.appliedModuleValues.postConnectCheck &&
                    AndroidManagedModules.allowOptionalReadyCheck(scope, it.requestedModuleValues),
            ))
        }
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
        if (slot.evidence?.requestedModuleValues?.postConnectCheck != true) {
            slot.diagnostic = State(DiagnosticId, Phase.Disabled, Reason.NotRequested, false, false)
            return false
        }
        if (slot.diagnosticPort == null || slot.evidence?.appliedModuleValues?.postConnectCheck != true) {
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
    @Synchronized fun start(ticket: Ticket, enabled: Boolean, powerSaver: Boolean = false): Int? {
        val slot = current(ticket)?.takeIf { it.diagnostic == null } ?: return null
        if (!enabled) {
            slot.diagnostic = State(DiagnosticId, Phase.Disabled, Reason.NotRequested, false, false)
            return null
        }
        // Battery Saver skips only this opted-in, automatic measurement. It does not
        // change tunnel routing, cancel a manual check, or spend the probe cooldown.
        if (powerSaver) {
            slot.diagnostic = State(DiagnosticId, Phase.Finished, Reason.PowerSaver, false, true)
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
        slot.probeHistoryRevision = historyRevision
        slot.diagnostic = State(DiagnosticId, Phase.Running, Reason.Activated, true, true)
        return port
    }

    @Synchronized fun isCurrent(ticket: Ticket): Boolean = current(ticket) != null

    @Synchronized fun finishMeasurement(ticket: Ticket, responseMs: Long, wallDurationMs: Long): Boolean {
        val check = if (responseMs in 1..AndroidModuleStatus514.MaxResponseMs) {
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Passed, responseMs)
        } else AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult)
        return finish(ticket, if (check.responseMs != null) Reason.Verified else Reason.ProbeFailed, wallDurationMs, check)
    }

    @Synchronized fun finishFailure(ticket: Ticket): Boolean =
        finish(ticket, Reason.ProbeFailed, check = AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Failed))

    @Synchronized fun finishCancelled(ticket: Ticket): Boolean =
        finish(ticket, Reason.Superseded)

    private fun finish(ticket: Ticket, reason: Reason, wallDurationMs: Long? = null,
                       check: AndroidModuleStatus514.Check? = null): Boolean {
        val slot = current(ticket)?.takeIf { it.diagnostic?.phase == Phase.Running } ?: return false
        val phase = when (reason) {
            Reason.Verified -> Phase.Finished
            Reason.ProbeFailed -> Phase.Failed
            else -> Phase.Waiting
        }
        slot.diagnostic = State(DiagnosticId, phase, reason, false, true)
        if (slot.probeHistoryRevision == historyRevision) {
            record(slot.sequence, reason, wallDurationMs, check)
        }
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

    /** Process-local ready-owner fence, never an IPC identifier. */
    @Synchronized fun readySequence(): Long? = active?.takeIf { it.ready && !it.failed }?.sequence

    @Synchronized fun snapshot(
        includeHistory: Boolean = true,
        getSplitTunnel: () -> AppliedVpnSplitTunnel? = { null },
    ): AndroidModuleStatus514.Snapshot {
        val current = active?.takeIf { it.ready && !it.failed }
        val split = if (current == null) null else getSplitTunnel()?.takeIf(AndroidModuleStatus514::validSplitTunnel)
        if (!includeHistory) return AndroidModuleStatus514.Snapshot(states(), emptyList(), splitTunnel = split)
        val recent = bounded.asReversed().asSequence().filter { it.check != null }
            .take(AndroidModuleStatus514.MaxChecks).toList()
        return AndroidModuleStatus514.Snapshot(states(), recent.map { checkNotNull(it.check) },
            current != null && recent.firstOrNull()?.sequence == current.sequence, split)
    }

    @Synchronized fun history(): List<Outcome> = bounded.toList()

    /** Forget retained outcomes without changing the route, current status or next-probe admission. */
    @Synchronized fun clearCheckHistory() {
        historyRevision++
        bounded.clear()
    }

    @Synchronized fun statistics(): Statistics {
        fun count(reason: Reason) = bounded.count { it.reason == reason }
        return Statistics(count(Reason.Verified), count(Reason.ProbeFailed), count(Reason.Superseded),
            count(Reason.Throttled))
    }

    @Synchronized fun states(desiredNow: AndroidManagedModules.Values? = null): List<State> {
        val slot = active
        return Definitions.map { (id, module) ->
            val evidence = slot?.evidence
            val applied = evidence?.appliedModuleValues?.get(module)
            val wanted = desiredNow?.get(module) ?: evidence?.requestedModuleValues?.get(module)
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
                wanted == true && evidence.omittedDomainRules.contains(module) ->
                    State(id, Phase.Disabled, Reason.DomainRuleNotIncluded, false, wanted)
                desiredNow == null && wanted == true && applied == false ->
                    State(id, Phase.Unsupported, Reason.RouteUnavailable, false, wanted)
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

    private fun record(sequence: Long, reason: Reason, wallDurationMs: Long? = null,
                       check: AndroidModuleStatus514.Check? = null) {
        if (bounded.size == ModuleCatalogData514.DecisionHistoryMax) bounded.removeFirst()
        bounded.addLast(Outcome(sequence, reason,
            wallDurationMs?.takeIf { it in 0..AndroidModuleStatus514.MaxResponseMs }, check))
    }

    private fun supported(slot: Active, id: String, diagnostic: Boolean = false): Boolean {
        val scope = slot.evidence?.scope ?: return false
        if (scope.path !in setOf(AndroidManagedModules.PathKind.GeneratedXray,
                AndroidManagedModules.PathKind.ManagedFoxBridge)) return false
        val module = Definitions.firstOrNull { it.first == id }?.second ?: return false
        val verified = scope.copy(diagnosticPathAvailable = diagnostic)
        return AndroidManagedModules.capability(verified, module) in setOf(
            AndroidManagedModules.Outcome.NextReadyEvent, AndroidManagedModules.Outcome.NextConnection,
            AndroidManagedModules.Outcome.AlreadyEnforced,
        )
    }

    companion object {
        private const val DiagnosticId = "connection_route_check"
        private val Definitions = listOf(
            "ad_block" to AndroidManagedModules.Module.Ads, "anti_tracking" to AndroidManagedModules.Module.Trackers,
            "udp_443_block" to AndroidManagedModules.Module.Udp443, DiagnosticId to AndroidManagedModules.Module.PostConnectCheck,
        )
        private val MinIntervalMs = ModuleCatalogData514.MinProbeIntervalSeconds * 1_000L
    }
}
