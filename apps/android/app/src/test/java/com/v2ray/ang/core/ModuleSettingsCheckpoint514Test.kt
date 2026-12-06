package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.nio.file.Files
import java.util.concurrent.CancellationException

class ModuleSettingsCheckpoint514Test {
    @TempDir lateinit var directory: File
    private val saved = ModuleSettingsCheckpoint514.Saved("eec8b92a-4a9d-4c08-9c51-8a5ace5fa3f1", Values(ads = true))
    private val baseline = ModulePreferenceRecord(8, Values(udp443 = true), "current-cas", "archive-epoch")
    private val binding = AndroidSmartRoutePolicy.Binding(
        AndroidSmartRoutePolicy.Route(Mode.Vpn, "ephemeral-profile", true), baseline, "ephemeral-session")
    private val review = ModuleSettingsCheckpoint514.Review(saved, baseline, binding)
    private val name = "connection-module-checkpoint-v1"
    private val store get() = ModuleSettingsCheckpoint514.Store(directory)

    @Test fun realRestartReadsOnlyOneBoundedAppOwnedCheckpoint() {
        assertEquals(ModuleSettingsCheckpoint514.Read.Empty, store.read())
        val first = requireNotNull(store.save(baseline.values) { true })
        val second = requireNotNull(store.save(saved.values) { true })
        assertNotEquals(first.token, second.token)
        assertEquals(ModuleSettingsCheckpoint514.Read.Found(second), store.read())
        val raw = File(directory, name).readText()
        assertTrue(raw.length <= 256)
        assertFalse(raw.contains(binding.session))
        assertFalse(raw.contains(binding.route.key))
        assertFalse(raw.contains(baseline.archiveEpoch))
        assertTrue(raw.contains("ad_block=1,anti_tracking=0,udp_443_block=0,connection_route_check=0"))
        assertEquals(listOf(name), directory.list()?.toList())
    }

    @Test fun cancelledOrStaleSaveLeavesPreviousFileUntouched() {
        val safe = requireNotNull(store.save(saved.values) { true })
        assertNull(store.save(Values()) { false })
        assertThrows(CancellationException::class.java) {
            store.save(Values()) { throw CancellationException() }
        }
        assertEquals(ModuleSettingsCheckpoint514.Read.Found(safe), store.read())
        assertEquals(listOf(name), directory.list()?.toList())
    }

    @Test fun interruptedWriterCanLeaveOnlyOneDiscardableStagingFile() {
        val safe = requireNotNull(store.save(saved.values) { true })
        File(directory, "$name.tmp").writeText("incomplete crash remnant")
        assertEquals(ModuleSettingsCheckpoint514.Read.Found(safe), store.read())
        assertNull(store.save(Values()) { false })
        assertEquals(listOf(name), directory.list()?.toList())
        assertEquals(ModuleSettingsCheckpoint514.Read.Found(safe), store.read())
    }

    @Test fun corruptOversizedAndLinkedRecordsFailClosed() {
        val found = requireNotNull(store.save(saved.values) { true })
        val path = File(directory, name)
        val raw = path.readText()
        path.writeText(raw.replace("ad_block=1", "ad_block=0"))
        assertEquals(ModuleSettingsCheckpoint514.Read.Unavailable, store.read())
        path.writeText("a".repeat(1_000))
        assertEquals(ModuleSettingsCheckpoint514.Read.Unavailable, store.read())
        assertNotNull(store.save(found.values) { true }) // Explicit Save can replace damage.
        val outside = File(directory, "unrelated").apply { writeText("unchanged") }
        Files.delete(path.toPath())
        Files.createSymbolicLink(path.toPath(), outside.toPath())
        assertEquals(ModuleSettingsCheckpoint514.Read.Unavailable, store.read())
        assertNotNull(store.save(Values()) { true })
        assertEquals("unchanged", outside.readText())
    }

    @Test fun unavailableDirectoryDoesNotWriteOrActLikeValidStorage() {
        val invalid = File(directory, "not-a-directory").apply { writeText("unrelated") }
        val inaccessible = ModuleSettingsCheckpoint514.Store(invalid)
        assertNull(inaccessible.save(Values()) { true })
        assertEquals(ModuleSettingsCheckpoint514.Read.Unavailable, inaccessible.read())
        assertEquals("unrelated", invalid.readText())
    }

    @Test fun freshReviewCanApplyAnOldCheckpointAsOneExactPreferenceTransaction() {
        var writes = 0
        val updated = ModuleSettingsCheckpoint514.restoreIfCurrent(review, baseline, binding,
            ModuleSettingsCheckpoint514.Read.Found(saved), {}) { changes ->
            writes++
            assertEquals(mapOf(Module.Ads to true, Module.Udp443 to false), changes)
            baseline.next(changes)
        }
        assertEquals(1, writes)
        assertEquals(saved.values, updated?.values)
        assertEquals(9L, updated?.revision)
        assertEquals(baseline.archiveEpoch, updated?.archiveEpoch)
    }

    @Test fun staleEpochRevisionScopeOrCheckpointNeverWrites() {
        fun attempt(record: ModulePreferenceRecord, approved: AndroidSmartRoutePolicy.Binding?,
                    checkpoint: ModuleSettingsCheckpoint514.Read) {
            assertNull(ModuleSettingsCheckpoint514.restoreIfCurrent(review, record, approved, checkpoint, {}) {
                fail("A stale review must not write")
            })
        }
        val found = ModuleSettingsCheckpoint514.Read.Found(saved)
        attempt(baseline.copy(archiveEpoch = "archive-after-restore"), binding, found)
        attempt(baseline.copy(revision = baseline.revision + 1), binding, found)
        attempt(baseline, binding.copy(session = "different-session"), found)
        attempt(baseline, binding.copy(route = binding.route.copy(key = "different-profile")), found)
        attempt(baseline, null, found)
        attempt(baseline, binding, ModuleSettingsCheckpoint514.Read.Unavailable)
        attempt(baseline, binding, ModuleSettingsCheckpoint514.Read.Found(saved.copy(token = found.saved.token + "x")))
    }

    @Test fun cannotRestoreNewDiagnosticsWithoutQualifiedCapabilityOrInRootMode() {
        val diagnostics = saved.copy(values = Values(postConnectCheck = true))
        val unqualified = binding.copy(route = binding.route.copy(diagnosticAvailable = false))
        assertNull(ModuleSettingsCheckpoint514.plan(review.copy(saved = diagnostics, binding = unqualified)))
        assertNull(ModuleSettingsCheckpoint514.plan(review.copy(binding = binding.copy(route = binding.route.copy(mode = Mode.Root)))))
        assertNotNull(ModuleSettingsCheckpoint514.plan(review.copy(saved = diagnostics)))
    }
}
