package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import java.io.File
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.NoSuchFileException
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.nio.file.StandardOpenOption.READ
import java.security.MessageDigest
import java.util.UUID

/** Smart settings are a device-local, bounded overlay, never a global flag or imported JSON issue. */
internal object AndroidSmartRoutePolicy {
    private val hashSyntax = Regex("[0-9a-f]{64}")
    private val tokenSyntax = Regex("[0-9a-f-]{36}")
    private val supportedModes = setOf(Mode.Vpn, Mode.ProxyOnly)

    data class Route(val mode: Mode, val key: String, val diagnosticAvailable: Boolean)
    data class Binding(val route: Route, val base: ModulePreferenceRecord, val session: String)
    data class Choice(val route: Route, val baseline: String, val values: Values)
    data class Review(val binding: Binding, val previous: Version, val profile: AndroidSmartEnginePlanner.Profile)
    data class RemovalReview(val binding: Binding, val previous: Version)
    data class Version(val revision: String = "", val choice: Choice? = null)
    data class Saved(val previous: Version, val committed: Version, val binding: Binding)

    /** UI affordance only. Storage still compares both the receipt version and route binding at commit. */
    fun canOfferUndo(saved: Saved, actual: Binding?, current: Version?): Boolean =
        saved.binding == actual && saved.committed == current

    data class Runtime(val binding: Binding, val choice: Choice) {
        val values get() = choice.values
    }

    /** No raw route/profile data is stored. The ID and mode are included to isolate equal configs. */
    fun digest(vararg parts: String): String {
        val md = MessageDigest.getInstance("SHA-256")
        for (part in parts) {
            val bytes = part.toByteArray(Charsets.UTF_8)
            md.update(bytes.size.toString().toByteArray(Charsets.US_ASCII))
            md.update(0.toByte())
            md.update(bytes)
        }
        return md.digest().joinToString("") { "%02x".format(it.toInt() and 0xff) }
    }

    private fun bits(values: Values): String =
        Module.entries.joinToString("") { if (values.get(it)) "1" else "0" }

    private fun values(bits: String) = Values(bits[0] == '1', bits[1] == '1', bits[2] == '1', bits[3] == '1')

    private fun baseline(record: ModulePreferenceRecord): String =
        digest(record.revision.toString(), record.token, record.archiveEpoch, bits(record.values))

    fun active(version: Version, binding: Binding, generatedOrdinaryXray: Boolean, blackholePresent: Boolean): Runtime? =
        version.choice?.takeIf {
            generatedOrdinaryXray && blackholePresent && binding.route.mode in supportedModes &&
                it.route == binding.route && it.baseline == baseline(binding.base) &&
                AndroidManagedModules.permitsPreferenceChange(binding.base.values, it.values)
        }?.let { Runtime(binding, it) }

    /**
     * A manual change can make the saved choice inert without deleting it. An explicit
     * Remove may still clean up only that same route's record; it cannot re-admit the choice.
     * The caller separately verifies the selected graph before committing any removal.
     */
    fun reviewRemoval(binding: Binding, version: Version): RemovalReview? =
        version.choice?.takeIf { binding.route.mode in supportedModes && it.route == binding.route }
            ?.let { RemovalReview(binding, version) }

    fun canRemove(review: RemovalReview, actual: Binding?, current: Version): Boolean =
        actual != null && actual == review.binding && current == review.previous &&
            reviewRemoval(actual, current) == review

    fun savedValues(version: Version, binding: Binding): Values =
        active(version, binding, generatedOrdinaryXray = true, blackholePresent = true)?.values ?: binding.base.values

    fun proposal(review: Review): AndroidSmartEnginePlanner.Proposal {
        val scope = AndroidManagedModules.Scope(0L, review.binding.route.mode, AndroidManagedModules.PathKind.GeneratedXray,
            blockRouteAvailable = true, diagnosticPathAvailable = review.binding.route.diagnosticAvailable)
        val snapshot = AndroidManagedModules.Snapshot(review.binding.base.revision, savedValues(review.previous, review.binding))
        val candidates = AndroidSmartEnginePlanner.preview(review.profile, snapshot, scope)
        val desired = candidates.rows.fold(snapshot.values) { current, row ->
            row.eligibleChange?.let { current.with(row.module, it) } ?: current
        }
        if (AndroidManagedModules.permitsPreferenceChange(review.binding.base.values, desired)) return candidates
        return candidates.copy(rows = java.util.Collections.unmodifiableList(candidates.rows.map { row ->
            if (row.eligibleChange == null) row else row.copy(
                capability = AndroidManagedModules.Outcome.GraphConstraint, eligibleChange = null,
                timing = AndroidSmartEnginePlanner.Timing.None,
            )
        }))
    }

    /** Both the reviewed session and exact settings revision must still match. No restart is requested. */
    fun decide(review: Review, actual: Binding?, current: Version): Choice? {
        if (actual != review.binding || current != review.previous || actual.route.mode !in supportedModes) return null
        var desired = savedValues(current, actual)
        val changes = proposal(review).rows.mapNotNull { row -> row.eligibleChange?.let { row.module to it } }
        if (changes.isEmpty()) return null
        for ((module, enabled) in changes) desired = desired.with(module, enabled)
        if (!AndroidManagedModules.permitsPreferenceChange(actual.base.values, desired)) return null
        return Choice(actual.route, baseline(actual.base), desired)
    }

    fun encode(version: Version): String {
        val choice = version.choice ?: return "1:${version.revision}:-\n"
        return "1:${version.revision}:${choice.route.mode.name}:${choice.route.key}:${if (choice.route.diagnosticAvailable) 1 else 0}:${choice.baseline}:${bits(choice.values)}\n"
    }

    fun decode(value: String): Version? {
        if (value.length > 200 || !value.endsWith("\n")) return null
        val p = value.dropLast(1).split(':')
        if (p[0] != "1" || p.size < 3 || !tokenSyntax.matches(p[1])) return null
        if (p.size == 3 && p[2] == "-") return Version(p[1])
        if (p.size != 7 || !hashSyntax.matches(p[3]) || p[4] !in setOf("0", "1") || !hashSyntax.matches(p[5]) ||
            !Regex("[01]{4}").matches(p[6])) return null
        val mode = supportedModes.firstOrNull { it.name == p[2] } ?: return null
        return Version(p[1], Choice(Route(mode, p[3], p[4] == "1"), p[5], values(p[6])))
    }

    /** Shared caller lock also protects the legacy aggregate and backup/restore epoch. */
    class Store(private val directory: File) {
        private val path = directory.toPath().resolve("connection-smart-route-v1")
        fun read(): Version? = try {
            Files.newInputStream(path, READ, NOFOLLOW_LINKS).use { input ->
                // Read one byte past the maximum without a potentially unbounded file read.
                val bytes = ByteArray(201)
                var n = 0
                while (n < bytes.size) {
                    val count = input.read(bytes, n, bytes.size - n)
                    if (count < 0) break
                    if (count == 0) return null
                    n += count
                }
                decode(String(bytes, 0, n, Charsets.US_ASCII))
            }
        } catch (_: NoSuchFileException) {
            Version()
        }

        /** First checkpoint is before staging; last checkpoint is immediately before one atomic rename. */
        fun replace(expected: Version, choice: Choice?, checkpoint: () -> Boolean): Version? {
            if (read() != expected || !checkpoint()) return null
            val next = Version(UUID.randomUUID().toString(), choice)
            val temp = File.createTempFile("smart-route-", ".tmp", directory)
            try {
                temp.outputStream().use {
                    it.write(encode(next).toByteArray(Charsets.US_ASCII))
                    it.fd.sync()
                }
                if (!checkpoint()) return null
                Files.move(temp.toPath(), path, ATOMIC_MOVE, REPLACE_EXISTING)
                return next
            } finally {
                temp.delete()
            }
        }
    }
}
