package com.v2ray.ang.core

import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.google.gson.JsonParser
import java.net.URI
import java.util.Base64

/** Private Xray transport settings; no settings or exception text is returned to the UI. */
internal object XDriveTransport {
    const val NETWORK = "xdrive"
    const val MAX_SETTINGS_LENGTH = 32_768
    private val uintFields = setOf(
        "segmentBytes", "flushIntervalMs", "pollIntervalMs", "maxPollIntervalMs",
        "sessionTtlSeconds", "concurrency", "eagerWindowMs", "holeTimeoutMs",
    )

    fun isTransport(name: String?): Boolean = name.equals(NETWORK, ignoreCase = true)

    /** The pinned Xray release rejects XDrive when VLESS encryption is blank or "none". */
    fun supportsVlessEncryption(value: String?): Boolean {
        val fields = value?.trim()?.split('.') ?: return false
        if (fields.size < 4 || fields[0] != "mlkem768x25519plus" ||
            fields[1] !in setOf("native", "xorpub", "random") || fields[2] !in setOf("0rtt", "1rtt")
        ) return false
        val keys = fields.drop(3).filter { it.length >= 20 }
        return keys.isNotEmpty() && keys.all { key ->
            '=' !in key && runCatching { Base64.getUrlDecoder().decode(key).size }.getOrNull() in setOf(32, 1184)
        }
    }

    fun parseSettings(raw: String?): JsonObject? {
        if (raw.isNullOrBlank() || raw.length > MAX_SETTINGS_LENGTH) return null
        val root = runCatching { JsonParser.parseString(raw) }.getOrNull()
            ?.takeIf { it.isJsonObject }?.asJsonObject ?: return null
        val service = root.string("service") ?: return null
        if (root.has("remoteFolder") && root.string("remoteFolder") == null) return null
        if (uintFields.any { key ->
                root.get(key)?.let { v ->
                    !v.isJsonPrimitive || !v.asJsonPrimitive.isNumber || v.asString.toUIntOrNull() == null
                } == true
            }) return null
        val secrets = root.get("secrets")?.takeIf { it.isJsonArray }?.asJsonArray
        if (root.has("secrets") && (secrets == null || secrets.any {
                !it.isJsonPrimitive || !it.asJsonPrimitive.isString
            })) return null
        return when (service) {
            "local" -> root
            "Google Drive", "google-drive" -> root.takeIf {
                secrets != null && secrets.size() == 3 && secrets.all { it.asString.isNotBlank() }
            }
            "s3" -> root.takeIf {
                val s3 = root.get("s3")?.takeIf { it.isJsonObject }?.asJsonObject
                val endpoint = s3?.string("endpoint")?.let { url -> runCatching { URI(url) }.getOrNull() }
                val bucket = s3?.string("bucket")
                endpoint != null && endpoint.scheme in setOf("https", "http") && !endpoint.host.isNullOrBlank() &&
                    endpoint.rawUserInfo == null && endpoint.rawQuery == null && endpoint.rawFragment == null &&
                    !bucket.isNullOrBlank() && bucket !in setOf(".", "..") && '/' !in bucket && '\\' !in bucket &&
                    secrets != null && secrets.size() in 2..3 && secrets.all { it.asString.isNotBlank() }
            }
            "template" -> root.takeIf { root.get("template")?.isJsonObject == true }
            else -> null
        }
    }

    /** Group/chain exports and raw custom configs may contain XDrive below the root. */
    fun containsPrivateTransport(raw: String): Boolean {
        if (raw.isBlank()) return false
        val root = runCatching { JsonParser.parseString(raw) }.getOrNull()
            ?: return raw.contains("xdrive", ignoreCase = true)
        val pending = ArrayDeque<JsonElement>().apply { add(root) }
        while (pending.isNotEmpty()) {
            val value = pending.removeLast()
            when {
                value.isJsonObject -> {
                    val obj = value.asJsonObject
                    if (obj.keySet().any { it.equals("xdriveSettings", ignoreCase = true) } ||
                        isTransport(obj.string("network")) || isTransport(obj.string("method"))
                    ) return true
                    pending.addAll(obj.asMap().values)
                }
                value.isJsonArray -> pending.addAll(value.asJsonArray)
            }
        }
        return false
    }

    private fun JsonObject.string(key: String): String? =
        get(key)?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isString }?.asString
}
