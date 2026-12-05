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

        fun requestId(version: String): String = REQUEST_PREFIX + version + ":" + UUID.randomUUID()

        fun requestVersion(requestId: String): String? =
            if (requestId.startsWith(REQUEST_PREFIX)) {
                requestId.removePrefix(REQUEST_PREFIX).substringBefore(':')
            } else null
    }
}
