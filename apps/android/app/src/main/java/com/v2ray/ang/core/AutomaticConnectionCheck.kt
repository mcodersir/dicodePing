package com.v2ray.ang.core

import java.util.UUID

/** A ready event can request at most one probe for the same connection intent. */
internal class AutomaticConnectionCheck {
    private var lastVersion: String? = null

    fun claimReady(version: String, enabled: Boolean, current: Boolean): Boolean {
        if (!current || version.isBlank() || lastVersion == version) return false
        lastVersion = version
        return enabled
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
