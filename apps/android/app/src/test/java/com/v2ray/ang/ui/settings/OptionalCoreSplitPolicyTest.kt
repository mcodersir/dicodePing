package com.v2ray.ang.ui.settings

import java.io.ByteArrayOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.util.concurrent.CancellationException
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class OptionalCoreSplitPolicyTest {
    private val payload = byteArrayOf(2, 4, 6)
    private val sha = MessageDigest.getInstance("SHA-256").digest(payload)
    private val pin = OptionalSplitPin(OptionalCoreSplit.AETHER, "arm64-v8a", 29,
        OptionalCoreSplitPolicy.APPLICATION_ID, 55_100_300, 3, sha)
    private val signer = setOf(OptionalCoreSplitPolicy.OFFICIAL_SIGNER_SHA256)
    private fun eligible(p: OptionalSplitPin = pin, sdk: Int = 36, version: Long = pin.versionCode,
                         host: String = pin.applicationId, abi: String = pin.abi,
                         signers: Set<String> = signer) =
        OptionalCoreSplitPolicy.eligible(p, sdk, host, version, abi, signers)

    @Test
    fun onlyExactVersionPackageSignerAndSupportedProcessAbiAreEligible() {
        assertTrue(eligible())
        assertFalse(eligible(sdk = 28))
        assertTrue(eligible(p = pin.copy(minSdk = 24), sdk = 24))
        assertTrue(eligible(p = pin.copy(minSdk = 28), sdk = 28))
        assertFalse(eligible(p = pin.copy(minSdk = 23), sdk = 23))
        assertFalse(eligible(sdk = 23))
        assertFalse(eligible(version = 55_100_301))
        assertFalse(eligible(host = "ir.dicode.ping"))
        assertFalse(eligible(abi = "armeabi-v7a"))
        assertFalse(eligible(p = pin.copy(abi = "x86"), abi = "x86"))
        assertFalse(eligible(signers = setOf("fixture-not-official")))
        assertFalse(eligible(signers = signer + "second-signer"))
        assertFalse(eligible(p = pin.copy(bytes = Long.MAX_VALUE)))
    }

    @Test
    fun abiComesFromElfAndProcessWidth() {
        fun header(cls: Int, machine: Int) = ByteArray(20).also {
            byteArrayOf(127, 69, 76, 70, cls.toByte(), 1, 1).copyInto(it)
            it[18] = machine.toByte()
        }
        assertEquals("arm64-v8a", OptionalCoreSplitPolicy.baseAbi(header(2, 183), true))
        assertEquals("armeabi-v7a", OptionalCoreSplitPolicy.baseAbi(header(1, 40), false))
        assertEquals("x86_64", OptionalCoreSplitPolicy.baseAbi(header(2, 62), true))
        assertEquals("x86", OptionalCoreSplitPolicy.baseAbi(header(1, 3), false))
        assertNull(OptionalCoreSplitPolicy.baseAbi(header(1, 40), true))
        assertNull(OptionalCoreSplitPolicy.baseAbi(header(2, 40), true))
        assertNull(OptionalCoreSplitPolicy.baseAbi(byteArrayOf(1), true))
    }

    @Test
    fun osSessionBytesAreExactlyPinnedAndCancellationIsNotSwallowed() {
        fun check(bytes: ByteArray, expected: Long = 3, digest: ByteArray = sha, active: () -> Unit = {}) =
            ByteArrayOutputStream().apply {
                OptionalCoreSplitPolicy.copyVerified(bytes.inputStream(), this, expected, digest, active)
            }.toByteArray()
        assertArrayEquals(payload, check(payload))
        assertThrows(IOException::class.java) { check(payload + byteArrayOf(0)) }
        assertThrows(IOException::class.java) { check(payload.copyOf(2)) }
        assertThrows(IOException::class.java) { check(payload.reversedArray()) }
        assertThrows(IOException::class.java) { check(payload, digest = ByteArray(31)) }
        assertThrows(CancellationException::class.java) { check(payload) { throw CancellationException() } }
    }
}
