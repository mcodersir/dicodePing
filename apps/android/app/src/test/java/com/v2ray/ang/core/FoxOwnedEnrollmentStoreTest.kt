package com.v2ray.ang.core

import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeoutOrNull
import org.junit.jupiter.api.Assertions.assertArrayEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataOutputStream
import java.io.IOException
import java.io.InputStream
import java.security.KeyPairGenerator
import java.security.spec.ECGenParameterSpec
import java.util.Base64
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

class FoxOwnedEnrollmentStoreTest {
    @Test
    fun `wire magic big endian and exact bytes`() {
        val ca = "synthetic ca".toByteArray()
        val out = ByteArrayOutputStream()
        FoxOwnedEnrollmentFrames.writeRequest(out, ca)
        assertArrayEquals(frame(0x44464531, ca.size, ca), out.toByteArray())
        val fixture = "synthetic identity".toByteArray()
        assertArrayEquals(fixture, FoxOwnedEnrollmentFrames.readIdentity(
            ByteArrayInputStream(frame(0x44464931, fixture.size, fixture)),
        ))
    }

    @Test
    fun `rejects wrong magic invalid length or truncation`() {
        for (invalid in listOf(
            frame(0x44464531, 1, byteArrayOf(1)),
            frame(0x44464931, -1), frame(0x44464931, 0),
            frame(0x44464931, FoxOwnedEnrollmentFrames.MAX_IDENTITY_BYTES + 1),
            frame(0x44464931, 2, byteArrayOf(1)), byteArrayOf(1, 2),
        )) {
            assertThrows(IOException::class.java) {
                FoxOwnedEnrollmentFrames.readIdentity(ByteArrayInputStream(invalid))
            }
        }
        val invalidRequest = ByteArrayOutputStream()
        assertThrows(IOException::class.java) {
            FoxOwnedEnrollmentFrames.writeRequest(invalidRequest, byteArrayOf())
        }
        assertTrue(invalidRequest.size() == 0)
    }

    @Test
    fun `accepts canonical empty-subject provider certificate and matching key`() {
        // This is a throwaway test key; never put it in a shipped app or profile.
        val doc = identity()
        assertTrue(FoxOwnedEnrollmentIdentity.valid(doc.toByteArray(), ISSUED + 30))
        assertTrue(FoxOwnedEnrollmentIdentity.valid(doc.replace(" \"\"\"\n$KEY\n\"\"\"",
            " \"" + KEY.replace("\n", "\\n") + "\\n\"").toByteArray(), ISSUED + 30))
    }

    @Test
    fun `rejects unsupported schema unsafe addressing and old certificates`() {
        val doc = identity()
        for (bad in listOf(
            doc + "device_id = \"duplicate\"\n",
            doc + "endpoint = \"external.invalid\"\n",
            doc.replace("certificate", "unexpected"),
            doc.replace("172.16.0.2/32", "127.0.0.1/32"),
            doc.replace("172.16.0.2/32", "172.16.0.2/0"),
            doc.replace("2606:4700:110::2/128", "fe80::1/128"),
            doc.replace("2606:4700:110::2/128", "remote.invalid"),
            doc.replace("device-1", "../device"),
            doc.replace("gateway_proxy = \"\"", "gateway_proxy = \"outside.invalid\""),
            doc.replace("fixture-token", "empty token"),
        ).filter { it != doc }) assertFalse(FoxOwnedEnrollmentIdentity.valid(bad.toByteArray(), ISSUED + 30))
        assertFalse(FoxOwnedEnrollmentIdentity.valid(doc.toByteArray(), ISSUED - 1))
        assertFalse(FoxOwnedEnrollmentIdentity.valid(doc.toByteArray(), ISSUED + 360L * 86_400L))
    }

    @Test
    fun `rejects nonmatching PKCS8 key or invalid certificate signature`() {
        val generator = KeyPairGenerator.getInstance("EC")
        generator.initialize(ECGenParameterSpec("secp256r1"))
        val wrongKey = pem("PRIVATE KEY", generator.generateKeyPair().private.encoded)
        assertFalse(FoxOwnedEnrollmentIdentity.valid(identity(key = wrongKey).toByteArray(), ISSUED + 30))
        val der = Base64.getDecoder().decode(CERT.lines().drop(1).dropLast(1).joinToString(""))
        der[der.lastIndex] = (der.last().toInt() xor 1).toByte()
        assertFalse(FoxOwnedEnrollmentIdentity.valid(identity(cert = pem("CERTIFICATE", der)).toByteArray(), ISSUED + 30))
    }

    @Test
    fun `requires private owner input remain open until complete output and successful child exit`() = runBlocking {
        val secret = "synthetic identity".toByteArray()
        val frame = frame(0x44464931, secret.size, secret)
        val ca = "synthetic ca".toByteArray()
        val child = FixtureProcess(ByteArrayInputStream(frame))
        assertArrayEquals(secret, FoxOwnedEnrollmentStore.exchange(child, ca))
        assertArrayEquals(frame(0x44464531, ca.size, ca), child.sent.toByteArray())
        for ((bytes, code) in listOf(frame to 1, (frame + 1.toByte()) to 0, frame.dropLast(1).toByteArray() to 0)) {
            assertNull(FoxOwnedEnrollmentStore.exchange(FixtureProcess(ByteArrayInputStream(bytes), code), ca))
        }
    }

    @Test
    fun `timeout destroys child and never returns a partial credential`() = runBlocking {
        val stopped = CountDownLatch(1)
        val child = FixtureProcess(object : InputStream() {
            override fun read(): Int {
                stopped.await(5, TimeUnit.SECONDS)
                return -1
            }
        }, stopped = stopped)
        assertNull(withTimeoutOrNull(100) {
            FoxOwnedEnrollmentStore.exchange(child, byteArrayOf(1))
        })
        assertTrue(child.killed.get())
    }

    private class FixtureProcess(
        private val received: InputStream,
        private val code: Int = 0,
        private val stopped: CountDownLatch? = null,
    ) : Process() {
        private val inputClosed = AtomicBoolean()
        val killed = AtomicBoolean()
        val sent = object : ByteArrayOutputStream() {
            override fun close() { inputClosed.set(true); super.close() }
        }
        override fun getOutputStream() = sent
        override fun getInputStream() = received
        override fun getErrorStream() = ByteArrayInputStream(byteArrayOf())
        override fun waitFor(): Int { check(!inputClosed.get()); return code }
        override fun exitValue() = code
        override fun destroy() { killed.set(true); stopped?.countDown() }
        override fun destroyForcibly(): Process { destroy(); return this }
    }

    private fun identity(key: String = KEY, cert: String = CERT): String = buildString {
        appendLine("device_id = \"device-1\"")
        appendLine("access_token = \"fixture-token\"")
        appendLine("cert_pem = \"\"\"")
        appendLine(cert)
        appendLine("\"\"\"")
        appendLine("key_pem = \"\"\"")
        appendLine(key)
        appendLine("\"\"\"")
        appendLine("cert_issued_at = $ISSUED")
        appendLine("ipv4 = \"172.16.0.2/32\"")
        appendLine("ipv6 = \"2606:4700:110::2/128\"")
        appendLine("wg_private_key = \"${Base64.getEncoder().encodeToString(ByteArray(32))}\"")
        appendLine("wg_peer_public_key = \"${Base64.getEncoder().encodeToString(ByteArray(32))}\"")
        appendLine("client_id = \"AAAA\"")
        appendLine("organization = \"\"")
        appendLine("gateway_proxy = \"\"")
        appendLine("assigned_endpoint = \"\"")
    }

    private fun pem(name: String, data: ByteArray): String = buildString {
        appendLine("-----BEGIN $name-----")
        Base64.getEncoder().encodeToString(data).chunked(64).forEach { appendLine(it) }
        append("-----END $name-----")
    }

    private fun frame(magic: Int, size: Int, body: ByteArray = byteArrayOf()): ByteArray =
        ByteArrayOutputStream().also { out ->
            DataOutputStream(out).apply { writeInt(magic); writeInt(size); write(body) }
        }.toByteArray()

    companion object {
        private const val ISSUED = 1796397896L
        private val CERT = """
        -----BEGIN CERTIFICATE-----
        MIHsMIGToAMCAQICAQAwCgYIKoZIzj0EAwIwADAeFw0yNjEyMDQxNTI0NTZaFw0y
        NzEyMDQxNTI0NTZaMAAwWTATBgcqhkjOPQIBBggqhkjOPQMBBwNCAAQk3WL3CZno
        STOzMDe3/LqACWghy6g9TwtjxqwW1dSKVm0RSsgWmluCIMb4gzdTTKGIWjO+JZ4t
        5qfT9Tk05gSHMAoGCCqGSM49BAMCA0gAMEUCIQDkfdh5vuKSUmjpIrrbHqZtTcrq
        aHOxQBvTAkBKcX2muQIgXgaEfjniIpWnVAHSpL/nzPdfSsEdYWewWB+1ldu3Xus=
        -----END CERTIFICATE-----
        """.trimIndent()
        private val KEY = """
        -----BEGIN PRIVATE KEY-----
        MIGHAgEAMBMGByqGSM49AgEGCCqGSM49AwEHBG0wawIBAQQgy9M6gFvjLm2sueUX
        IOxolHY4bbrjCp+o/qBB/pISA6uhRANCAAQk3WL3CZnoSTOzMDe3/LqACWghy6g9
        TwtjxqwW1dSKVm0RSsgWmluCIMb4gzdTTKGIWjO+JZ4t5qfT9Tk05gSH
        -----END PRIVATE KEY-----
        """.trimIndent()
    }
}
