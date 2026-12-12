package com.v2ray.ang.ui.settings

import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.security.MessageDigest

internal enum class OptionalCoreSplit(val splitName: String, val supportedAbis: Set<String>) {
    AETHER("dicode_aether", setOf("arm64-v8a", "armeabi-v7a", "x86_64")),
}

internal data class OptionalSplitPin(
    val core: OptionalCoreSplit,
    val abi: String,
    val minSdk: Int,
    val applicationId: String,
    val versionCode: Long,
    val bytes: Long,
    val sha256: ByteArray,
)

internal object OptionalCoreSplitPolicy {
    const val APPLICATION_ID = "ir.dicode.ping.fdroid"
    const val OFFICIAL_SIGNER_SHA256 = "0a483317ee0bd0e2aea48d2be72c30f206d3cceb3f178ea18ca22a17d6cdfcc0"
    const val MIN_SUPPORTED_SDK = 24
    private const val MAX_SPLIT_BYTES = 192L * 1024 * 1024

    // Supports Android 7-9 (API 24..28) as well as API 29+ across arm64-v8a, armeabi-v7a, and x86_64.
    fun eligible(pin: OptionalSplitPin, sdk: Int, app: String, version: Long, abi: String,
                 installedSignerDigests: Set<String>): Boolean =
        pin.applicationId == APPLICATION_ID && app == APPLICATION_ID &&
            pin.versionCode > 0 && pin.versionCode == version &&
            pin.minSdk in MIN_SUPPORTED_SDK..29 && sdk >= pin.minSdk &&
            sdk >= MIN_SUPPORTED_SDK && pin.abi == abi && abi in pin.core.supportedAbis &&
            pin.bytes in 1..MAX_SPLIT_BYTES && pin.sha256.size == 32 &&
            installedSignerDigests == setOf(OFFICIAL_SIGNER_SHA256)

    // Read the ELF header of the app-owned base Fox helper, not the device's list of ABIs.
    // A 64-bit-capable phone can have a 32-bit installed APK. No native binary is loaded here.
    fun baseAbi(header: ByteArray, processIs64Bit: Boolean): String? {
        if (header.size < 20 || !header.copyOfRange(0, 4).contentEquals(byteArrayOf(127, 69, 76, 70)) ||
            header[5] != 1.toByte() || header[6] != 1.toByte()) return null
        val expectedClass = if (processIs64Bit) 2.toByte() else 1.toByte()
        if (header[4] != expectedClass || header[19] != 0.toByte()) return null
        return when (header[18].toInt()) {
            183.toByte().toInt() -> if (processIs64Bit) "arm64-v8a" else null
            40 -> if (!processIs64Bit) "armeabi-v7a" else null
            62 -> if (processIs64Bit) "x86_64" else null
            3 -> if (!processIs64Bit) "x86" else null
            else -> null
        }
    }

    /** Hash exactly the bytes written into the OS session before permitting commit. */
    fun copyVerified(input: InputStream, output: OutputStream, expectedBytes: Long,
                     expectedSha: ByteArray, checkActive: () -> Unit) {
        if (expectedBytes !in 1..MAX_SPLIT_BYTES || expectedSha.size != 32) throw rejected()
        val sha = MessageDigest.getInstance("SHA-256")
        val scratch = ByteArray(64 * 1024)
        var copied = 0L
        while (true) {
            checkActive()
            val n = input.read(scratch)
            if (n < 0) break
            if (n == 0 || copied + n > expectedBytes) throw rejected()
            sha.update(scratch, 0, n)
            output.write(scratch, 0, n)
            copied += n
        }
        checkActive()
        if (copied != expectedBytes || !MessageDigest.isEqual(sha.digest(), expectedSha)) throw rejected()
    }

    private fun rejected() = IOException("Official optional core split rejected")
}
