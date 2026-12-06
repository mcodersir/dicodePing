package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class FoxWarpInstallTest {
    private val sha = "0123456789abcdef".repeat(4)
    private val manifest = """{"providers":{"arm64-v8a":{"api":28,"file":"libdicode_fox_owned_entry.so","sha256":"$sha"}},"schema":1}""" + "\n"

    @Test fun exactSignedProviderDigestIsDecoded() {
        val expected = ByteArray(32) { i -> sha.substring(i * 2, i * 2 + 2).toInt(16).toByte() }
        assertArrayEquals(expected, FoxWarpInstall.parseDigest(manifest.byteInputStream()))
    }

    @Test fun unsupportedMalformedOrNoncanonicalAssetsFailClosed() {
        listOf(
            "", manifest.trimEnd(), manifest.replace("arm64-v8a", "x86_64"),
            manifest.replace("\"api\":28", "\"api\":29"), manifest.replace(sha, sha.uppercase()),
            manifest.replace("\"schema\":1", "\"schema\":1,\"schema\":1"),
            manifest.replace("libdicode_fox_owned_entry.so", "aether.so"), manifest + "a".repeat(2000)
        ).forEach { assertNull(FoxWarpInstall.parseDigest(it.byteInputStream())) }
    }
}
