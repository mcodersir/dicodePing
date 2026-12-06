package com.v2ray.ang.core

import java.util.concurrent.CancellationException

/**
 * A point-in-time claim about Android's policy for this installed app's *ready, owned* VPN.
 * It is neither a packet test nor a guarantee that every profile/app has the same policy.
 */
internal object AndroidVpnLockdownEvidence514 {
    const val MinObservationApi = 29

    enum class Status {
        ConfirmedOsLockdown,
        AlwaysOnDisabled,
        LockdownDisabled,
        UnsupportedApi,
        NoReadyOwner,
        NotVpnMode,
        OwnerChanged,
        SystemFlagsUnavailable,
        SystemFlagsUnstable,
    }

    fun encode(status: Status): String = "DVL1:${status.name}"

    fun decode(encoded: String): Status? =
        if (encoded.length !in 6..40 || !encoded.startsWith("DVL1:")) null
        else Status.entries.singleOrNull { it.name == encoded.substring(5) }

    data class Flags(val alwaysOn: Boolean, val lockdown: Boolean)

    /**
     * The owner fence is supplied by the daemon and must match its exact ready generation.
     * Android exposes two separate reads; inconsistent evidence is unknown, not "protected."
     */
    fun observe(
        sdk: Int,
        ownsExactReadyGeneration: () -> Boolean,
        readFlags: () -> Flags,
    ): Status {
        if (sdk < MinObservationApi) return Status.UnsupportedApi
        return try {
            if (!ownsExactReadyGeneration()) return Status.NoReadyOwner
            val first = readFlags()
            if (!ownsExactReadyGeneration()) return Status.OwnerChanged
            val second = readFlags()
            if (!ownsExactReadyGeneration()) return Status.OwnerChanged
            if (first != second || second.lockdown && !second.alwaysOn) return Status.SystemFlagsUnstable
            when {
                second.lockdown && second.alwaysOn -> Status.ConfirmedOsLockdown
                second.alwaysOn -> Status.LockdownDisabled
                else -> Status.AlwaysOnDisabled
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (_: RuntimeException) {
            Status.SystemFlagsUnavailable
        }
    }
}
