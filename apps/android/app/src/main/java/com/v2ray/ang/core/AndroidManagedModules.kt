package com.v2ray.ang.core

import com.google.gson.JsonObject
import java.io.IOException
import java.nio.channels.FileChannel
import java.nio.channels.OverlappingFileLockException
import java.nio.file.Files
import java.nio.file.LinkOption.NOFOLLOW_LINKS
import java.nio.file.NoSuchFileException
import java.nio.file.Path
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.nio.file.StandardOpenOption.CREATE
import java.nio.file.StandardOpenOption.READ
import java.nio.file.StandardOpenOption.WRITE
import java.util.concurrent.TimeUnit

/** App-owned existing connection modules, separate from runtime state and imported configs. */
internal class AndroidManagedModules(
    private val store: Store,
    private val catalog: AndroidModuleCatalogPolicy514 = AndroidModuleCatalogPolicy514.current,
) {
    enum class Module { Ads, Trackers, Udp443, PostConnectCheck }
    enum class PathKind { GeneratedXray, ManagedFoxBridge, ImportedJson, ProxyChain, Measurement, Other }
    enum class Mode { Vpn, ProxyOnly, Root, Unknown }
    enum class Outcome {
        NextConnection, NextReadyEvent, Unchanged, ReadOnlyConfiguration, UnsupportedMode,
        UnsupportedPath, BlockRouteUnavailable, DiagnosticPathUnavailable, AlreadyEnforced, GraphConstraint,
    }

    /** Evidence must come from the selected runtime, not user preference, a protocol label, or JSON. */
    data class Scope(
        val generation: Long,
        val mode: Mode,
        val path: PathKind,
        val blockRouteAvailable: Boolean = false,
        val diagnosticPathAvailable: Boolean = false,
        val udp443AlreadyEnforced: Boolean = false,
    )

    data class Values(
        val ads: Boolean = false,
        val trackers: Boolean = false,
        val udp443: Boolean = false,
        val postConnectCheck: Boolean = false,
    ) {
        fun get(module: Module): Boolean = when (module) {
            Module.Ads -> ads
            Module.Trackers -> trackers
            Module.Udp443 -> udp443
            Module.PostConnectCheck -> postConnectCheck
        }

        fun with(module: Module, enable: Boolean): Values = when (module) {
            Module.Ads -> copy(ads = enable)
            Module.Trackers -> copy(trackers = enable)
            Module.Udp443 -> copy(udp443 = enable)
            Module.PostConnectCheck -> copy(postConnectCheck = enable)
        }
    }

    data class Snapshot(val revision: Long, val values: Values)
    data class Change(val module: Module, val enable: Boolean)
    data class Decision(val change: Change, val outcome: Outcome)
    @ConsistentCopyVisibility
    data class Draft internal constructor(
        val base: Snapshot,
        val scope: Scope,
        val decisions: List<Decision>,
        val desired: Values,
    )

    sealed interface Result {
        data class Saved(val snapshot: Snapshot) : Result
        data object Unchanged : Result
        data object Conflict : Result
        data object ReviewRequired : Result
    }

    interface Store {
        fun read(): Snapshot
        /** Compare the full baseline (including unmigrated legacy flags). */
        fun replace(expected: Snapshot, values: Values, beforeCommit: () -> Unit): Snapshot?
    }

    fun snapshot(): Snapshot = store.read()

    fun prepare(snapshot: Snapshot, scope: Scope, changes: List<Change>): Draft {
        require(scope.generation >= 0L)
        require(changes.size <= Module.entries.size && changes.map(Change::module).toSet().size == changes.size)
        var desired = snapshot.values
        val decisions = changes.sortedBy { it.module.ordinal }.map { change ->
            val outcome = if (snapshot.values.get(change.module) == change.enable) Outcome.Unchanged
            else if (!change.enable) {
                // A stale saved selection can always be removed without touching the runtime config.
                if (change.module == Module.PostConnectCheck) Outcome.NextReadyEvent else Outcome.NextConnection
            } else catalog.capability(scope, change.module)
            if (outcome == Outcome.NextConnection || outcome == Outcome.NextReadyEvent) {
                desired = desired.with(change.module, change.enable)
            }
            Decision(change, outcome)
        }
        if (!catalog.permitsChange(snapshot.values, desired)) {
            return Draft(snapshot, scope, decisions.map { decision ->
                if (decision.outcome == Outcome.NextConnection || decision.outcome == Outcome.NextReadyEvent)
                    decision.copy(outcome = Outcome.GraphConstraint) else decision
            }, snapshot.values)
        }
        return Draft(snapshot, scope, decisions, desired)
    }

    /**
     * Execute off the UI thread. A successful atomic rename is the one commit point.
     * The caller may use an ensureActive/current-generation checkpoint; cancellation thrown
     * before replacement never saves anything. After success, do not report the save as rolled back.
     */
    fun commit(
        draft: Draft,
        actualScope: () -> Scope,
        acceptCompatibleSubset: Boolean = false,
        checkpoint: () -> Unit = {},
    ): Result {
        checkpoint()
        val actual = actualScope()
        if (draft.scope != actual || draft != prepare(draft.base, actual, draft.decisions.map(Decision::change))) {
            return Result.Conflict
        }
        if (!catalog.permitsChange(draft.base.values, draft.desired) ||
            draft.decisions.any { it.outcome == Outcome.GraphConstraint }) return Result.ReviewRequired
        val allowed = setOf(Outcome.NextConnection, Outcome.NextReadyEvent, Outcome.Unchanged, Outcome.AlreadyEnforced)
        if (!acceptCompatibleSubset && draft.decisions.any { it.outcome !in allowed }) return Result.ReviewRequired
        if (draft.base.values == draft.desired) {
            return if (store.read() == draft.base) Result.Unchanged else Result.Conflict
        }
        return try {
            val saved = store.replace(draft.base, draft.desired) {
                checkpoint()
                if (actualScope() != actual) throw ScopeChanged()
            } ?: return Result.Conflict
            Result.Saved(saved)
        } catch (_: ScopeChanged) {
            Result.Conflict
        }
    }

    private class ScopeChanged : RuntimeException()

    companion object {
        internal const val LEGACY_DIAGNOSTIC_KEY = "pref_dicode_auto_connection_check"

        fun legacyValues(read: (String) -> Boolean) = Values(
            ads = read(ConnectionAdBlock.SETTING),
            trackers = read(ConnectionAdBlock.TRACKERS_SETTING),
            udp443 = read(ConnectionAdBlock.UDP443_SETTING),
            postConnectCheck = read(LEGACY_DIAGNOSTIC_KEY),
        )

        fun capability(scope: Scope, module: Module): Outcome =
            AndroidModuleCatalogPolicy514.current.capability(scope, module)

        internal fun permitsPreferenceChange(before: Values, after: Values): Boolean =
            AndroidModuleCatalogPolicy514.current.permitsChange(before, after)

        internal fun effectiveModuleValues(scope: Scope, values: Values): Values =
            AndroidModuleCatalogPolicy514.current.eligibleValues(scope, values)

        fun generatedRoutingPlan(
            scope: Scope, snapshot: Snapshot,
            exceptions: ModuleDomainExceptions514.Families = ModuleDomainExceptions514.Families.Empty,
        ): ConnectionAdBlock.Plan? {
            if (scope.path != PathKind.GeneratedXray) return null
            return with(effectiveModuleValues(scope, snapshot.values)) {
                val scoped = exceptions.takeIf { ModuleDomainExceptions514.isQualifiedScope(scope) }
                    ?: ModuleDomainExceptions514.Families.Empty
                ConnectionAdBlock.plan(ads, ConnectionAdBlock.ProfilePath.BuiltInXray, trackers, udp443, scoped)
            }
        }

        /** Only the explicitly indicated app-owned Fox bridge is eligible. Never mutates the argument. */
        fun managedFoxBridgeCopy(
            scope: Scope, snapshot: Snapshot, generated: JsonObject, blockTag: String,
        ): ConnectionAdBlock.BridgeCopy? {
            if (scope.path != PathKind.ManagedFoxBridge) return null
            val values = effectiveModuleValues(scope, snapshot.values)
            if (!values.ads && !values.trackers && !values.udp443) return null
            val copy = generated.deepCopy()
            val domains = ConnectionAdBlock.applyToManagedBridge(
                copy, values.ads, ConnectionAdBlock.ProfilePath.ManagedFox, blockTag, values.trackers, values.udp443,
            )
            return if (copy == generated) null else ConnectionAdBlock.BridgeCopy(copy, domains)
        }

        fun allowOptionalReadyCheck(scope: Scope, values: Values): Boolean =
            values.postConnectCheck && effectiveModuleValues(scope, values).postConnectCheck
    }
}

/**
 * One app-private immutable record, not four sequential writes. All new writers must use this
 * interprocess lock and atomic rename. A missing record consults the current legacy settings
 * without materializing them; a corrupt record fails closed rather than silently reverting them.
 */
internal class LocalAndroidModulePolicyStore(
    private val privateDirectory: Path,
    private val readLegacy: () -> AndroidManagedModules.Values,
) : AndroidManagedModules.Store {
    private val record = privateDirectory.resolve("managed-modules-v1")
    private val lock = privateDirectory.resolve("managed-modules-v1.lock")

    override fun read(): AndroidManagedModules.Snapshot {
        try {
            Files.newInputStream(record, READ, NOFOLLOW_LINKS).use { stream ->
                val bytes = ByteArray(64)
                var length = 0
                while (length < bytes.size) {
                    val count = stream.read(bytes, length, bytes.size - length)
                    if (count < 0) break
                    if (count == 0) throw IOException("Module preference read stalled")
                    length += count
                }
                if (length == bytes.size) throw IOException("Oversized module preference record")
                val match = FORMAT.matchEntire(String(bytes, 0, length, Charsets.US_ASCII))
                    ?: throw IOException("Invalid module preference record")
                val revision = match.groupValues[1].toLongOrNull() ?: throw IOException("Invalid module preference revision")
                val bits = match.groupValues[2]
                return AndroidManagedModules.Snapshot(revision, AndroidManagedModules.Values(
                    bits[0] == '1', bits[1] == '1', bits[2] == '1', bits[3] == '1',
                ))
            }
        } catch (_: NoSuchFileException) {
            return AndroidManagedModules.Snapshot(0, readLegacy())
        }
    }

    override fun replace(
        expected: AndroidManagedModules.Snapshot,
        values: AndroidManagedModules.Values,
        beforeCommit: () -> Unit,
    ): AndroidManagedModules.Snapshot? {
        beforeCommit()
        FileChannel.open(lock, CREATE, WRITE, NOFOLLOW_LINKS).use { channel ->
            val deadline = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(500)
            while (true) {
                beforeCommit()
                val acquired = try { channel.tryLock() } catch (_: OverlappingFileLockException) { null }
                if (acquired != null) acquired.use {
                    val before = read()
                    if (before != expected) return null
                    if (before.revision == Long.MAX_VALUE) throw IOException("Module preference revision exhausted")
                    val next = AndroidManagedModules.Snapshot(before.revision + 1, values)
                    val temp = Files.createTempFile(privateDirectory, ".managed-modules-", ".tmp")
                    try {
                        val bits = AndroidManagedModules.Module.entries.joinToString("") { if (values.get(it)) "1" else "0" }
                        temp.toFile().outputStream().use { file ->
                            file.write("DM1:${next.revision}:$bits\n".toByteArray(Charsets.US_ASCII))
                            file.fd.sync()
                        }
                        beforeCommit()
                        Files.move(temp, record, ATOMIC_MOVE, REPLACE_EXISTING)
                        return next
                    } finally {
                        // Cleanup failure after an atomic save must not turn it into a false failure.
                        runCatching { Files.deleteIfExists(temp) }
                    }
                }
                if (System.nanoTime() - deadline >= 0L) throw IOException("Module preference transaction busy")
                Thread.sleep(10)
            }
        }
    }

    companion object {
        private val FORMAT = Regex("DM1:([1-9][0-9]{0,18}):([01]{4})\n")
    }
}
