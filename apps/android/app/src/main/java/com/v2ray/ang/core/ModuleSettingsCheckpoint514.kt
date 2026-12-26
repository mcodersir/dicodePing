package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.PathKind
import com.v2ray.ang.core.AndroidManagedModules.Scope
import com.v2ray.ang.core.AndroidManagedModules.Values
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

/** Manual local checkpoint. Never serializes route/revision/epoch/session information. */
internal object ModuleSettingsCheckpoint514 {
    private const val MaxBytes = 256
    private val canonicalToken = Regex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}")
    private val keys = linkedMapOf(
        Module.Ads to "ad_block", Module.Trackers to "anti_tracking",
        Module.Udp443 to "udp_443_block", Module.PostConnectCheck to "connection_route_check",
    )

    data class Saved(val token: String, val values: Values)
    sealed interface Read {
        data object Empty : Read
        data object Unavailable : Read
        data class Found(val saved: Saved) : Read
    }

    /** Review object stays in memory. The app-owned graph is inspected before reading or writing it. */
    data class Review(
        val saved: Saved, val baseline: ModulePreferenceRecord,
        val binding: AndroidSmartRoutePolicy.Binding,
    ) {
        fun changes(): Map<Module, Boolean> =
            Module.entries.filter { baseline.values.get(it) != saved.values.get(it) }
                .associateWith(saved.values::get)
    }

    fun plan(review: Review): Map<Module, Boolean>? {
        if (review.binding.base != review.baseline) return null
        val route = review.binding.route
        if (route.mode !in setOf(Mode.Vpn, Mode.ProxyOnly)) return null
        val scope = Scope(0L, route.mode, PathKind.GeneratedXray, blockRouteAvailable = true,
            diagnosticPathAvailable = route.diagnosticAvailable)
        val changes = review.changes()
        if (!AndroidManagedModules.permitsPreferenceChange(review.baseline.values, review.saved.values) ||
            changes.any { (module, enabled) ->
                val capability = AndroidManagedModules.capability(scope, module)
                enabled && capability !in setOf(Outcome.NextConnection, Outcome.NextReadyEvent)
            }) return null
        return changes
    }

    /** Call under the same module/backup interprocess gate as the live preference record. */
    fun restoreIfCurrent(
        review: Review, current: ModulePreferenceRecord, binding: AndroidSmartRoutePolicy.Binding?,
        checkpoint: Read, beforeWrite: () -> Unit, write: (Map<Module, Boolean>) -> ModulePreferenceRecord?,
    ): ModulePreferenceRecord? {
        if (review.baseline != current || review.binding != binding || checkpoint != Read.Found(review.saved)) return null
        val changes = plan(review) ?: return null
        beforeWrite()
        return if (changes.isEmpty()) current else write(changes)
    }

    internal fun encode(saved: Saved): String {
        val fields = keys.entries.joinToString(",") { (module, id) -> "$id=${if (saved.values.get(module)) 1 else 0}" }
        val payload = "1:${saved.token}:$fields"
        return "$payload:${AndroidSmartRoutePolicy.digest("module-prefs-checkpoint", payload)}\n"
    }

    internal fun decode(raw: String): Saved? {
        if (raw.length > MaxBytes || !raw.endsWith("\n")) return null
        val parts = raw.dropLast(1).split(':')
        if (parts.size != 4 || parts[0] != "1" || !canonicalToken.matches(parts[1])) return null
        val rows = parts[2].split(',')
        if (rows.size != keys.size) return null
        var values = Values()
        for ((index, entry) in keys.entries.withIndex()) {
            val prefix = "${entry.value}="
            val row = rows[index]
            if (row != prefix + "0" && row != prefix + "1") return null
            values = values.with(entry.key, row.last() == '1')
        }
        val saved = Saved(parts[1], values)
        return saved.takeIf { encode(it) == raw }
    }

    /** One bounded app-private no-backup file; existing backups are unaffected. */
    class Store(private val directory: File) {
        private val path = directory.toPath().resolve("connection-module-checkpoint-v1")
        private val temp = path.resolveSibling("connection-module-checkpoint-v1.tmp")

        fun read(): Read = try {
            Files.newInputStream(path, READ, NOFOLLOW_LINKS).use { stream ->
                val bytes = ByteArray(MaxBytes + 1)
                var n = 0
                while (n < bytes.size) {
                    val count = stream.read(bytes, n, bytes.size - n)
                    if (count < 0) break
                    if (count == 0) return Read.Unavailable
                    n += count
                }
                decode(String(bytes, 0, n, Charsets.US_ASCII))?.let(Read::Found) ?: Read.Unavailable
            }
        } catch (_: NoSuchFileException) {
            if (Files.isDirectory(path.parent)) Read.Empty else Read.Unavailable
        } catch (_: IOException) {
            Read.Unavailable
        } catch (_: SecurityException) {
            Read.Unavailable
        }

        /** Caller holds the interprocess gate. Only one staging pathname can outlive a crash. */
        fun save(values: Values, beforeCommit: () -> Boolean): Saved? {
            val next = Saved(UUID.randomUUID().toString(), values)
            return try {
                Files.deleteIfExists(temp)
                try {
                    FileChannel.open(temp, CREATE_NEW, WRITE, NOFOLLOW_LINKS).use { channel ->
                        val bytes = ByteBuffer.wrap(encode(next).toByteArray(Charsets.US_ASCII))
                        while (bytes.hasRemaining()) if (channel.write(bytes) <= 0) throw IOException("Checkpoint write stalled")
                        channel.force(true)
                    }
                    if (!beforeCommit()) return null
                    Files.move(temp, path, ATOMIC_MOVE, REPLACE_EXISTING)
                    next
                } finally {
                    Files.deleteIfExists(temp)
                }
            } catch (_: IOException) {
                null
            } catch (_: SecurityException) {
                null
            }
        }
    }
}
