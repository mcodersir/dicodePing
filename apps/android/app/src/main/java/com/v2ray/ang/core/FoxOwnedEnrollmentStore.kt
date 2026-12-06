package com.v2ray.ang.core

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.nio.file.Files
import java.nio.file.attribute.PosixFilePermission
import java.nio.file.attribute.PosixFilePermissions
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.interfaces.ECKey
import java.security.spec.PKCS8EncodedKeySpec
import java.security.spec.X509EncodedKeySpec
import java.time.LocalDateTime
import java.time.ZoneOffset
import java.util.Base64
import kotlin.coroutines.resume

/**
 * This prerequisite has no UI or VPN launcher integration. The platform owner
 * must hold an exclusive pre-VPN lease blocking any app VPN start throughout the
 * call, and revoke/cancel it on owner loss. This registration child has no VPN
 * socket protection; it is deliberately not usable for in-tunnel renewal.
 */
internal object FoxOwnedEnrollmentStore {
    private const val PROVIDER = "libdicode_fox_owned_entry.so"
    private const val MAX_PROVIDER = 64L * 1024 * 1024
    private const val MODE_MASK = 0x1ff
    private const val PRIVATE_DIR = 0x1c0 // 0700
    private const val PRIVATE_FILE = 0x180 // 0600
    private val gate = Mutex()

    /** The digest and roots must both come only from the signed application's reviewed assets. */
    suspend fun provision(
        context: Context,
        reviewedExecutableSha256: ByteArray,
        reviewedCaPem: ByteArray,
        holdsExclusivePreVpnLease: () -> Boolean,
    ): Boolean = gate.withLock {
        if (reviewedExecutableSha256.size != 32 || !FoxOwnedEnrollmentFrames.validCaSize(reviewedCaPem.size)) {
            return@withLock false
        }
        val digest = reviewedExecutableSha256.clone()
        val roots = reviewedCaPem.clone()
        withContext(Dispatchers.IO) {
            fun permitted(): Boolean = runCatching {
                if (!holdsExclusivePreVpnLease()) return@runCatching false
                val manager = context.getSystemService(ConnectivityManager::class.java) ?: return@runCatching false
                val network = manager.activeNetwork ?: return@runCatching false
                val capabilities = manager.getNetworkCapabilities(network) ?: return@runCatching false
                capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) &&
                    capabilities.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN) &&
                    !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
            }.getOrDefault(false)

            try {
                if (!permitted()) return@withContext false
                val nativeRoot = File(context.applicationInfo.nativeLibraryDir).canonicalFile
                val provider = directChild(nativeRoot, PROVIDER)
                val executableStat = Os.lstat(provider.path)
                if (!OsConstants.S_ISREG(executableStat.st_mode) || executableStat.st_mode and 0x12 != 0 ||
                    !provider.canExecute() || !matchesDigest(provider, digest)
                ) return@withContext false

                val ownerRoot = context.noBackupFilesDir.canonicalFile
                val state = directChild(ownerRoot, "fox-warp-entry")
                try {
                    Os.mkdir(state.path, PRIVATE_DIR)
                } catch (error: ErrnoException) {
                    if (error.errno != OsConstants.EEXIST) throw error
                }
                checkPrivateDirectory(state)
                val target = directChild(state, "masque.toml")
                checkExistingTarget(target)
                if (!permitted()) return@withContext false
                val child = ProcessBuilder(provider.path, "--enroll")
                    .directory(state)
                    .redirectError(File("/dev/null"))
                    .apply { environment().clear() }
                    .start()
                val body = try {
                    withTimeoutOrNull(85_000) {
                        coroutineScope {
                            val owner = this
                            val monitor = launch {
                                while (permitted()) delay(50)
                                owner.cancel(OwnerRevoked())
                            }
                            try {
                                if (!permitted()) null else exchange(child, roots)
                            } catch (_: OwnerRevoked) {
                                null
                            } finally {
                                monitor.cancel()
                            }
                        }
                    }
                } catch (_: OwnerRevoked) {
                    null
                } finally {
                    runCatching { child.destroyForcibly() }
                } ?: return@withContext false

                try {
                    if (!FoxOwnedEnrollmentIdentity.valid(body) || !permitted()) return@withContext false
                    promote(state, target, body, ::permitted)
                } finally {
                    body.fill(0)
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (_: Exception) {
                false
            }
        }
    }

    private class OwnerRevoked : CancellationException()

    private fun directChild(parent: File, name: String): File {
        val child = File(parent, name)
        if (child != child.canonicalFile) throw IOException("Protected enrollment path rejected")
        return child
    }

    private fun matchesDigest(provider: File, expected: ByteArray): Boolean {
        val digest = MessageDigest.getInstance("SHA-256")
        var count = 0L
        provider.inputStream().use { input ->
            val bytes = ByteArray(32 * 1024)
            while (true) {
                val n = input.read(bytes)
                if (n < 0) break
                count += n
                if (count > MAX_PROVIDER) return false
                digest.update(bytes, 0, n)
            }
        }
        return count > 0 && MessageDigest.isEqual(digest.digest(), expected)
    }

    private fun checkPrivateDirectory(dir: File) {
        val stat = Os.lstat(dir.path)
        if (!OsConstants.S_ISDIR(stat.st_mode) || stat.st_mode and MODE_MASK != PRIVATE_DIR ||
            stat.st_uid != android.os.Process.myUid()
        ) throw IOException("Protected enrollment directory rejected")
    }

    private fun checkExistingTarget(target: File) {
        try {
            val stat = Os.lstat(target.path)
            if (!OsConstants.S_ISREG(stat.st_mode) || stat.st_mode and MODE_MASK != PRIVATE_FILE ||
                stat.st_uid != android.os.Process.myUid() || stat.st_nlink != 1L ||
                stat.st_size !in 1L..FoxOwnedEnrollmentFrames.MAX_IDENTITY_BYTES.toLong()
            ) throw IOException("Protected enrollment file rejected")
        } catch (error: ErrnoException) {
            if (error.errno != OsConstants.ENOENT) throw error
        }
    }

    private suspend fun promote(
        directory: File, target: File, body: ByteArray, permitted: () -> Boolean,
    ): Boolean {
        checkPrivateDirectory(directory)
        checkExistingTarget(target)
        val permissions = PosixFilePermissions.asFileAttribute(
            setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE),
        )
        val staged = Files.createTempFile(directory.toPath(), ".masque-", ".stage", permissions).toFile()
        try {
            val stat = Os.lstat(staged.path)
            if (!OsConstants.S_ISREG(stat.st_mode) || stat.st_mode and MODE_MASK != PRIVATE_FILE ||
                stat.st_uid != android.os.Process.myUid() || stat.st_nlink != 1L
            ) return false
            FileOutputStream(staged).use { output ->
                output.write(body)
                output.fd.sync()
            }
            currentCoroutineContext().ensureActive()
            if (!permitted()) return false
            checkExistingTarget(target)
            Os.rename(staged.path, target.path)
            return true
        } finally {
            staged.delete()
        }
    }

    internal suspend fun exchange(child: java.lang.Process, roots: ByteArray): ByteArray? =
        suspendCancellableCoroutine { waiter ->
            waiter.invokeOnCancellation { runCatching { child.destroyForcibly() } }
            try {
                Thread({
                    var body: ByteArray? = null
                    try {
                        // Do not close stdin until the owner gets success; EOF
                        // before then is cancellation in the native protocol.
                        FoxOwnedEnrollmentFrames.writeRequest(child.outputStream, roots)
                        body = FoxOwnedEnrollmentFrames.readIdentity(child.inputStream)
                        if (child.inputStream.read() != -1 || child.waitFor() != 0) {
                            body.fill(0)
                            body = null
                        }
                    } catch (_: Exception) {
                        body?.fill(0)
                        body = null
                    } finally {
                        runCatching { child.destroyForcibly() }
                        runCatching { child.outputStream.close() }
                        runCatching { child.inputStream.close() }
                    }
                    if (waiter.isActive) {
                        waiter.resume(body) { _, undelivered, _ -> undelivered?.fill(0) }
                    } else {
                        body?.fill(0)
                    }
                }, "fox-owned-enrollment").apply { isDaemon = true }.start()
            } catch (_: Exception) {
                runCatching { child.destroyForcibly() }
                if (waiter.isActive) waiter.resume(null)
            }
        }
}

internal object FoxOwnedEnrollmentFrames {
    private const val MAX_CA_BYTES = 2 * 1024 * 1024
    const val MAX_IDENTITY_BYTES = 32 * 1024
    private const val REQUEST = 0x44464531 // DFE1
    private const val RESPONSE = 0x44464931 // DFI1

    fun validCaSize(size: Int): Boolean = size in 1..MAX_CA_BYTES

    fun writeRequest(output: OutputStream, ca: ByteArray) {
        if (!validCaSize(ca.size)) throw IOException("Enrollment frame rejected")
        DataOutputStream(output).apply {
            writeInt(REQUEST)
            writeInt(ca.size)
            write(ca)
            flush()
        }
    }

    fun readIdentity(input: InputStream): ByteArray {
        val wire = DataInputStream(input)
        if (wire.readInt() != RESPONSE) throw IOException("Enrollment frame rejected")
        val size = wire.readInt()
        if (size !in 1..MAX_IDENTITY_BYTES) throw IOException("Enrollment frame rejected")
        val body = ByteArray(size)
        try {
            wire.readFully(body)
            return body
        } catch (error: IOException) {
            body.fill(0)
            throw error
        }
    }
}

/** Strict subset of the pinned native TOML wire format, not a generic TOML parser. */
internal object FoxOwnedEnrollmentIdentity {
    private const val USABLE_SECONDS = 358L * 86_400L
    private val known = setOf(
        "device_id", "access_token", "cert_pem", "key_pem", "cert_issued_at", "ipv4", "ipv6",
        "wg_private_key", "wg_peer_public_key", "client_id", "organization", "gateway_proxy", "assigned_endpoint",
    )
    private val unused = setOf("organization", "gateway_proxy", "assigned_endpoint")

    fun valid(bytes: ByteArray, now: Long = System.currentTimeMillis() / 1000): Boolean = try {
        require(bytes.size in 1..FoxOwnedEnrollmentFrames.MAX_IDENTITY_BYTES)
        require(bytes.all { it == '\n'.code.toByte() || it in 0x20..0x7e })
        val fields = parse(bytes.toString(Charsets.US_ASCII))
        require(fields.keys == known)
        require(fields.getValue("device_id").matches(Regex("[A-Za-z0-9_-]{1,128}")))
        val token = fields.getValue("access_token")
        require(token.length in 1..8192 && token.all { it in '!'..'~' })
        require(unused.all { fields.getValue(it).isEmpty() })
        require(Base64.getDecoder().decode(fields.getValue("wg_private_key")).contentEquals(ByteArray(32)))
        require(Base64.getDecoder().decode(fields.getValue("wg_peer_public_key")).contentEquals(ByteArray(32)))
        require(Base64.getDecoder().decode(fields.getValue("client_id")).contentEquals(ByteArray(3)))
        val issued = fields.getValue("cert_issued_at").toLong()
        require(now > 0 && issued in 1..now && now - issued < USABLE_SECONDS)
        require(validIpv4(fields.getValue("ipv4")))
        require(fields.getValue("ipv6").let { it.isEmpty() || validIpv6(it) })
        require(matchingUsableKeys(fields, now, issued))
        true
    } catch (_: Exception) {
        false
    }

    private fun parse(text: String): Map<String, String> {
        val out = mutableMapOf<String, String>()
        val lines = text.split('\n').iterator()
        while (lines.hasNext()) {
            val line = lines.next()
            if (line.isEmpty() && !lines.hasNext()) break
            val key = line.substringBefore(" = ", "")
            require(key in known && key !in out)
            val raw = line.substringAfter(" = ")
            val value = when {
                key == "cert_issued_at" -> {
                    require(raw.matches(Regex("[1-9][0-9]{0,18}")))
                    raw
                }
                raw == "\"\"\"" || raw == "'''" -> {
                    require(key == "cert_pem" || key == "key_pem")
                    val value = StringBuilder()
                    var closed = false
                    while (lines.hasNext()) {
                        val inner = lines.next()
                        if (inner == raw) { closed = true; break }
                        require(!inner.contains(raw))
                        value.append(inner).append('\n')
                    }
                    require(closed)
                    value.toString()
                }
                raw.length >= 2 && raw.first() == '\'' && raw.last() == '\'' -> {
                    val inner = raw.substring(1, raw.lastIndex)
                    require('\'' !in inner)
                    inner
                }
                else -> decodeBasic(raw)
            }
            out[key] = value
        }
        return out
    }

    private fun decodeBasic(value: String): String {
        require(value.length >= 2 && value.first() == '"' && value.last() == '"')
        return buildString {
            var i = 1
            while (i < value.lastIndex) {
                val c = value[i++]
                when (c) {
                    '"' -> error("Invalid value")
                    '\\' -> {
                        require(i < value.lastIndex)
                        append(when (value[i++]) {
                            'n' -> '\n'
                            '"' -> '"'
                            '\\' -> '\\'
                            else -> error("Invalid escape")
                        })
                    }
                    else -> append(c)
                }
            }
        }
    }

    private fun literal(value: String, max: Int): String? {
        val address = value.substringBefore('/')
        if ('/' !in value) return address
        val prefix = value.substringAfter('/')
        if (!prefix.matches(Regex("[0-9]{1,3}")) || prefix.toInt() !in 1..max) return null
        return address
    }

    private fun validIpv4(value: String): Boolean {
        val groups = literal(value, 32)?.split('.') ?: return false
        if (groups.size != 4 || groups.any { !it.matches(Regex("0|[1-9][0-9]{0,2}")) || it.toInt() > 255 }) return false
        val ip = groups.map(String::toInt)
        return ip[0] != 0 && ip[0] != 127 && ip[0] !in 224..239 &&
            !(ip[0] == 169 && ip[1] == 254) && ip.any { it != 255 }
    }

    private fun validIpv6(value: String): Boolean {
        val address = literal(value, 128) ?: return false
        val compressed = "::" in address
        val groups = if (compressed) {
            val ends = address.split("::")
            if (ends.size != 2) return false
            val before = ends[0].takeIf(String::isNotEmpty)?.split(':').orEmpty()
            val after = ends[1].takeIf(String::isNotEmpty)?.split(':').orEmpty()
            if (before.size + after.size >= 8) return false
            before + List(8 - before.size - after.size) { "0" } + after
        } else address.split(':')
        if (groups.size != 8 || groups.any { !it.matches(Regex("[0-9A-Fa-f]{1,4}")) }) return false
        val ip = groups.map { it.toInt(16) }
        return !(ip.take(7).all { it == 0 } && ip.last() in 0..1) &&
            ip[0] and 0xff00 != 0xff00 && ip[0] and 0xffc0 != 0xfe80 &&
            !(ip.take(5).all { it == 0 } && ip[5] == 0xffff)
    }

    private fun matchingUsableKeys(fields: Map<String, String>, now: Long, issued: Long): Boolean {
        // The pinned provider's self-signed client cert deliberately has an
        // empty issuer and subject. Some JVM CertificateFactory implementations
        // reject it; this bounded parser only accepts that exact key structure.
        val cert = pem(fields.getValue("cert_pem"), "CERTIFICATE")
        val keyDer = pem(fields.getValue("key_pem"), "PRIVATE KEY")
        try {
            val root = Der(cert)
            val certificate = Der(root.read(0x30).value)
            root.done()
            val tbs = certificate.read(0x30)
            val info = Der(tbs.value)
            require(info.read(0xa0).value.contentEquals(hex("020102")))
            require(info.read(0x02).value.contentEquals(byteArrayOf(0)))
            val algorithm = hex("300a06082a8648ce3d040302") // ECDSA with SHA-256
            require(info.read(0x30).encoded.contentEquals(algorithm))
            require(info.read(0x30).value.isEmpty()) // issuer
            val validity = Der(info.read(0x30).value)
            val start = validity.time()
            val end = validity.time()
            validity.done()
            require(start <= issued && issued - start <= 300 && start <= now &&
                end - now > 7L * 86_400L && end - start <= 366L * 86_400L)
            require(info.read(0x30).value.isEmpty()) // subject
            val spki = info.read(0x30)
            info.done()
            val spkiFields = Der(spki.value)
            // id-ecPublicKey with explicit named curve prime256v1.
            require(spkiFields.read(0x30).encoded.contentEquals(hex("301306072a8648ce3d020106082a8648ce3d030107")))
            val publicBits = spkiFields.read(0x03).value
            require(publicBits.size == 66 && publicBits[0] == 0.toByte() && publicBits[1] == 4.toByte())
            spkiFields.done()
            require(certificate.read(0x30).encoded.contentEquals(algorithm))
            val signatureBits = certificate.read(0x03).value
            require(signatureBits.size in 9..81 && signatureBits[0] == 0.toByte())
            certificate.done()

            val keys = KeyFactory.getInstance("EC")
            val publicKey = keys.generatePublic(X509EncodedKeySpec(spki.encoded))
            val privateKey = keys.generatePrivate(PKCS8EncodedKeySpec(keyDer))
            require((privateKey as? ECKey)?.params?.curve?.field?.fieldSize == 256)
            require(Signature.getInstance("SHA256withECDSA").run {
                initVerify(publicKey)
                update(tbs.encoded)
                verify(signatureBits.copyOfRange(1, signatureBits.size))
            })
            val challenge = "Dicode Fox enrollment key pair check".toByteArray(Charsets.US_ASCII)
            val proof = Signature.getInstance("SHA256withECDSA").run {
                initSign(privateKey)
                update(challenge)
                sign()
            }
            return Signature.getInstance("SHA256withECDSA").run {
                initVerify(publicKey)
                update(challenge)
                verify(proof)
            }
        } finally {
            keyDer.fill(0)
        }
    }

    private fun hex(value: String): ByteArray =
        value.chunked(2).map { it.toInt(16).toByte() }.toByteArray()

    private class Der(private val bytes: ByteArray) {
        private var position = 0

        data class Element(val encoded: ByteArray, val value: ByteArray)

        fun read(expected: Int): Element {
            val start = position
            require(readByte() == expected)
            val count = readByte()
            val length = if (count < 128) count else {
                val octets = count and 0x7f
                require(octets in 1..2)
                var n = readByte()
                require(n != 0)
                if (octets == 2) n = (n shl 8) or readByte()
                require(n >= 128)
                n
            }
            require(length <= bytes.size - position)
            val end = position + length
            val element = Element(bytes.copyOfRange(start, end), bytes.copyOfRange(position, end))
            position = end
            return element
        }

        fun time(): Long {
            require(position < bytes.size)
            val kind = bytes[position].toInt() and 0xff
            require(kind == 0x17 || kind == 0x18)
            val text = read(kind).value.toString(Charsets.US_ASCII)
            val yearDigits = if (kind == 0x17) 2 else 4
            require(text.length == yearDigits + 11 && text.last() == 'Z' &&
                text.dropLast(1).all { it in '0'..'9' })
            val shortYear = text.take(yearDigits).toInt()
            val year = if (yearDigits == 4) shortYear else shortYear + if (shortYear < 50) 2000 else 1900
            val rest = text.substring(yearDigits, text.lastIndex).chunked(2).map(String::toInt)
            return LocalDateTime.of(year, rest[0], rest[1], rest[2], rest[3], rest[4]).toEpochSecond(ZoneOffset.UTC)
        }

        fun done() { require(position == bytes.size) }

        private fun readByte(): Int {
            require(position < bytes.size)
            return bytes[position++].toInt() and 0xff
        }
    }

    private fun pem(text: String, kind: String): ByteArray {
        val lines = text.removeSuffix("\n").split('\n')
        require(lines.size in 3..100 && lines.first() == "-----BEGIN $kind-----" && lines.last() == "-----END $kind-----")
        require(lines.subList(1, lines.lastIndex).all { it.matches(Regex("[A-Za-z0-9+/=]{1,76}")) })
        return Base64.getDecoder().decode(lines.subList(1, lines.lastIndex).joinToString(""))
    }
}
