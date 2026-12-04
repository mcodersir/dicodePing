package com.v2ray.ang.core

import android.content.Context
import android.os.Build
import android.os.Process
import java.io.File
import java.io.InputStream

/** Availability is derived from the signed app, never from a profile or optional download. */
internal object FoxWarpInstall {
    private const val MANIFEST = "dicode/fox-owned-entry/allowlist-v1.json"
    private const val LIBRARY = "libdicode_fox_owned_entry.so"
    private const val LIMIT = 1024
    private val canonical = Regex(
        """\{"providers":\{"arm64-v8a":\{"api":28,"file":"libdicode_fox_owned_entry\.so","sha256":"([0-9a-f]{64})"\}\},"schema":1\}\n"""
    )

    fun pinnedDigest(context: Context): ByteArray? {
        // Use the ABI of the running process, not the list of ABIs the device can emulate.
        val arch = System.getProperty("os.arch") ?: return null
        if (Build.VERSION.SDK_INT < 28 || !Process.is64Bit() || arch !in setOf("aarch64", "arm64")) return null
        return runCatching {
            val root = File(context.applicationInfo.nativeLibraryDir).canonicalFile
            val provider = File(root, LIBRARY)
            if (provider.canonicalFile != provider || !provider.isFile || !provider.canExecute()) return null
            context.assets.open(MANIFEST).use(::parseDigest)
        }.getOrNull()
    }

    /** Exact canonical format produced by the audited staging verifier. */
    internal fun parseDigest(input: InputStream): ByteArray? {
        val bytes = ByteArray(LIMIT + 1)
        var used = 0
        while (used < bytes.size) {
            val n = input.read(bytes, used, bytes.size - used)
            if (n < 0) break
            if (n == 0) return null
            used += n
        }
        if (used == 0 || used > LIMIT || bytes.take(used).any { it < 0 }) return null
        val match = canonical.matchEntire(String(bytes, 0, used, Charsets.US_ASCII)) ?: return null
        val hex = match.groupValues[1]
        return ByteArray(32) { i -> hex.substring(i * 2, i * 2 + 2).toInt(16).toByte() }
    }
}
