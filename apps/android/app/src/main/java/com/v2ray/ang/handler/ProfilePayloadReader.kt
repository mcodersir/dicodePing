package com.v2ray.ang.handler

import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.dto.entities.ProfilePayloadSnapshot
import java.security.MessageDigest
import kotlin.io.encoding.Base64

/** Read exact current persisted JSON once, reuse its parsed representation only when bytes match. */
internal object ProfilePayloadReader {
    fun read(raw: String?, previous: ProfilePayloadSnapshot?, parse: (String) -> ProfileItem?): ProfilePayloadSnapshot? {
        if (raw.isNullOrBlank()) return null
        val revision = Base64.Default.encode(MessageDigest.getInstance("SHA-256").digest(raw.toByteArray(Charsets.UTF_8)))
        if (previous?.revision == revision) return previous
        return parse(raw)?.let { ProfilePayloadSnapshot(it, revision) }
    }
}
