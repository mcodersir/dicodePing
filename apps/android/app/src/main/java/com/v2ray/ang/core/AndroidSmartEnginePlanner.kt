package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.Scope
import com.v2ray.ang.core.AndroidManagedModules.Snapshot
import java.util.Collections

/** A read-only preview. Applicators must independently revalidate the baseline and route. */
internal object AndroidSmartEnginePlanner {
    enum class Profile { Performance, Balanced, Security, Stability, Custom }
    enum class Timing { None, NextGeneratedConnection, NextReadyEvent }
    enum class Effective { NotObserved }

    data class Row(
        val module: Module,
        val saved: Boolean?,
        val requested: Boolean?,
        /** Null means there is no verified route evidence, not that the module is unsupported. */
        val capability: Outcome?,
        /** Null means no change may be offered, not that the preference should be switched off. */
        val eligibleChange: Boolean?,
        val timing: Timing,
    ) {
        // This preview has no access to the currently running session.
        val effective: Effective get() = Effective.NotObserved
    }

    data class Proposal(
        val profile: Profile,
        val baseline: Snapshot?,
        val reviewedScope: Scope?,
        val rows: List<Row>,
    ) {
        val reconnectAutomatically: Boolean get() = false
        val requiresNewConnectionToTakeEffect: Boolean get() = rows.any { it.timing == Timing.NextGeneratedConnection }
    }

    // Future modules must be opted in explicitly. Never invent runtime capability from a preset.
    private val modules = listOf(Module.Ads, Module.Trackers, Module.PostConnectCheck, Module.Udp443)

    fun preview(profile: Profile, saved: Snapshot?, scope: Scope?): Proposal {
        val baseline = saved?.takeIf { it.revision >= 0L }
        val reviewed = scope?.takeIf { it.generation >= 0L && it.mode != AndroidManagedModules.Mode.Unknown }
        val rows = modules.map { module ->
            val prior = baseline?.values?.get(module)
            val requested = request(profile, module)
            val capability = reviewed?.let { AndroidManagedModules.capability(it, module) }
            val change = requested?.takeIf {
                prior != null && it != prior &&
                    (capability == Outcome.NextConnection || capability == Outcome.NextReadyEvent)
            }
            val timing = when {
                change == null -> Timing.None
                capability == Outcome.NextReadyEvent -> Timing.NextReadyEvent
                else -> Timing.NextGeneratedConnection
            }
            Row(module, prior, requested, capability, change, timing)
        }
        return Proposal(profile, baseline, reviewed, Collections.unmodifiableList(rows))
    }

    private fun request(profile: Profile, module: Module): Boolean? = when (profile) {
        // Only the optional diagnostic; this does not change mandatory readiness or health.
        Profile.Performance -> if (module == Module.PostConnectCheck) false else null
        Profile.Balanced -> when (module) {
            Module.Ads, Module.PostConnectCheck -> true
            else -> null
        }
        Profile.Security -> when (module) {
            Module.Ads, Module.Trackers, Module.PostConnectCheck -> true
            else -> null
        }
        Profile.Stability -> if (module == Module.PostConnectCheck) true else null
        Profile.Custom -> null
    }
}
