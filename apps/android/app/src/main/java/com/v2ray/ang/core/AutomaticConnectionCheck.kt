package com.v2ray.ang.core

import java.util.UUID

/**
 * Claims the work before any asynchronous preference read so duplicate READY events do not queue
 * extra work. A claim is consumed even when consent is off or its pending check is cancelled.
 * The version identifies a connection request, not the native profile or a service generation.
 */
internal class AutomaticConnectionCheck {
    private var lastVersion: String? = null

    fun claimReady(version: String, current: Boolean): Boolean {
        if (!current || version.isBlank() || lastVersion == version) return false
        lastVersion = version
        return true
    }

    companion object {
        private const val REQUEST_PREFIX = "automatic-connection:"

        fun requestId(version: String, generation: String): String =
            REQUEST_PREFIX + version + ":" + generation + ":" + UUID.randomUUID()

        fun requestGeneration(requestId: String): String? {
            if (!requestId.startsWith(REQUEST_PREFIX) || requestId.length > 192) return null
            val parts = requestId.removePrefix(REQUEST_PREFIX).split(':', limit = 4)
            if (parts.size != 3 || parts[0].isBlank() || !canonicalToken(parts[2])) return null
            return parts[1].takeIf(::canonicalToken)
        }

        private fun canonicalToken(value: String): Boolean =
            value.length == 36 && runCatching { UUID.fromString(value).toString() == value }.getOrDefault(false)

        fun requestVersion(requestId: String): String? =
            if (requestId.startsWith(REQUEST_PREFIX)) {
                requestId.removePrefix(REQUEST_PREFIX).substringBefore(':')
            } else null
    }
}

/** Optional and one-shot; unrelated to the native core's start/ready handshake. */
internal class DaemonAutomaticCheckAdmission {
    private var current: String? = null
    private var ready = false
    private var claimed = false

    @Synchronized fun begin(): String = UUID.randomUUID().toString().also {
        current = it
        ready = false
        claimed = false
    }

    @Synchronized fun markReady(generation: String): String? =
        generation.takeIf { current == generation }?.also { ready = true }

    @Synchronized fun claim(generation: String?): Boolean {
        if (generation == null || current != generation || !ready || claimed) return false
        claimed = true
        return true
    }

    @Synchronized fun isCurrent(generation: String?): Boolean =
        generation != null && ready && claimed && generation == current

    @Synchronized fun invalidate(expected: String? = null) {
        if (expected == null || expected == current) {
            current = null
            ready = false
            claimed = false
        }
    }
}
