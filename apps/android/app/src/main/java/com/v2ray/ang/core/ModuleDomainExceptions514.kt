package com.v2ray.ang.core

import java.io.File
import java.io.IOException
import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.NoSuchFileException
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.nio.file.StandardOpenOption.CREATE_NEW
import java.nio.file.StandardOpenOption.READ
import java.nio.file.StandardOpenOption.WRITE
import java.util.UUID

/** A subtraction mask over the exact shipped families, not a DNS exception or routing allowlist. */
internal object ModuleDomainExceptions514 {
    private const val Count = 14
    private const val Max = (1 shl Count) - 1
    private const val MaxBytes = 64
    private val record = Regex("1:([0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}):([0-9]{1,5})\\n")

    @JvmInline value class Families(val mask: Int) {
        init { require(mask in 0..Max) }
        fun contains(index: Int): Boolean = index in 0 until Count && (mask and (1 shl index)) != 0
        fun toggled(index: Int): Families {
            require(index in 0 until Count)
            return Families(mask xor (1 shl index))
        }
        fun indices(): List<Int> = (0 until Count).filter(::contains)
        companion object { val Empty = Families(0) }
    }

    data class Revision(val token: String, val families: Families) {
        companion object { val Empty = Revision("", Families.Empty) }
    }

    fun isQualifiedScope(scope: AndroidManagedModules.Scope): Boolean =
        scope.path == AndroidManagedModules.PathKind.GeneratedXray && scope.blockRouteAvailable &&
            (scope.mode == AndroidManagedModules.Mode.Vpn || scope.mode == AndroidManagedModules.Mode.ProxyOnly)

    fun forGeneratedRoute(
        actualMode: AndroidManagedModules.Mode?, scope: AndroidManagedModules.Scope, ordinary: Boolean,
        values: AndroidManagedModules.Values, read: () -> Revision?,
    ): Families = if (actualMode == scope.mode && ordinary && isQualifiedScope(scope) && (values.ads || values.trackers))
        read()?.families ?: Families.Empty else Families.Empty

    internal fun encode(revision: Revision): String = "1:${revision.token}:${revision.families.mask}\n"
    internal fun decode(raw: String): Revision? {
        if (raw.length > MaxBytes) return null
        val match = record.matchEntire(raw) ?: return null
        val value = match.groupValues.last().toIntOrNull()?.takeIf { it in 0..Max } ?: return null
        return Revision(match.groupValues[1], Families(value)).takeIf { encode(it) == raw }
    }

    /** Single app-local file. Call under the same cross-process lock as module preferences. */
    class Store(directory: File) {
        private val path = directory.toPath().resolve("connection-module-domain-exceptions-v1")
        private val staging = path.resolveSibling("connection-module-domain-exceptions-v1.tmp")

        fun read(): Revision? = try {
            Files.newInputStream(path, READ, NOFOLLOW_LINKS).use { stream ->
                val bytes = ByteArray(MaxBytes + 1)
                var n = 0
                while (n < bytes.size) {
                    val count = stream.read(bytes, n, bytes.size - n)
                    if (count < 0) break
                    if (count == 0) return null
                    n += count
                }
                decode(String(bytes, 0, n, Charsets.US_ASCII))
            }
        } catch (_: NoSuchFileException) {
            Revision.Empty
        } catch (_: IOException) {
            null
        } catch (_: SecurityException) {
            null
        }

        fun replace(expected: Revision, desired: Families, beforeCommit: () -> Boolean): Revision? {
            if (read() != expected) return null
            if (expected.families == desired) return expected.takeIf { beforeCommit() }
            val next = Revision(UUID.randomUUID().toString(), desired)
            return try {
                Files.deleteIfExists(staging)
                try {
                    FileChannel.open(staging, CREATE_NEW, WRITE, NOFOLLOW_LINKS).use { channel ->
                        val bytes = ByteBuffer.wrap(encode(next).toByteArray(Charsets.US_ASCII))
                        while (bytes.hasRemaining()) if (channel.write(bytes) <= 0) throw IOException()
                        channel.force(true)
                    }
                    if (!beforeCommit()) return null
                    Files.move(staging, path, ATOMIC_MOVE, REPLACE_EXISTING)
                    next
                } finally {
                    Files.deleteIfExists(staging)
                }
            } catch (_: IOException) {
                null
            } catch (_: SecurityException) {
                null
            }
        }
    }
}
