package com.v2ray.ang.core

/** Daemon-reported, non-secret identity of the verified running helper. */
internal data class FoxLiveSession(val accountId: String, val guid: String, val country: String) {
    fun encode(): ByteArray = "$accountId\n$guid\n$country".encodeToByteArray()

    companion object {
        fun decode(bytes: ByteArray?): FoxLiveSession? {
            val parts = bytes?.decodeToString()?.split('\n') ?: return null
            if (parts.size != 3 || !parts[0].matches(Regex("[a-fA-F0-9]{32}")) || parts[1].isBlank() ||
                parts[1].length > 128 || !parts[2].matches(Regex("REC|[A-Z]{2}"))) return null
            return FoxLiveSession(parts[0], parts[1], parts[2])
        }
        fun preferredAccount(ids: List<String>, current: String?, active: FoxLiveSession?): String? =
            active?.accountId?.takeIf(ids::contains) ?: current?.takeIf(ids::contains) ?: ids.firstOrNull()
    }
}
