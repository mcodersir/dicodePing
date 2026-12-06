package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.core.AndroidSmartRoutePolicy as Policy
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.util.concurrent.CancellationException

class AndroidSmartRoutePolicyTest {
    @TempDir lateinit var directory: File
    private val route = Policy.Route(Mode.Vpn, Policy.digest("fixture", "profile-a"), true)
    private val base = ModulePreferenceRecord.legacy(Values(udp443 = true))
    private val accepted = Policy.Binding(route, base, "first")
    private val blank = Policy.Version()
    private val review = Policy.Review(accepted, blank, Profile.Security)

    @Test fun onlyExactOrdinaryRuntimeConsumesRouteScopedSettings() {
        val choice = requireNotNull(Policy.decide(review, accepted, blank))
        val next = Policy.Version("ec711acb-c518-436d-87d7-88cd90b7554c", choice)
        val admitted = requireNotNull(Policy.active(next, accepted.copy(session = "new deliberate connection"), true, true))
        assertEquals(Values(ads = true, trackers = true, udp443 = true, postConnectCheck = true), admitted.values)
        assertFalse(base.values.ads)
        assertNull(Policy.active(next, accepted, false, true))
        assertNull(Policy.active(next, accepted, true, false))
        assertNull(Policy.active(next, accepted.copy(route = route.copy(mode = Mode.Root)), true, true))
        assertNull(Policy.active(next, accepted.copy(route = route.copy(mode = Mode.ProxyOnly)), true, true))
        assertNull(Policy.active(next, accepted.copy(route = route.copy(key = Policy.digest("different profile"))), true, true))
        assertNull(Policy.active(next, accepted.copy(base = base.copy(archiveEpoch = "restored")), true, true))
        assertNull(Policy.active(next, accepted.copy(base = requireNotNull(base.next(mapOf(Module.Ads to true)))), true, true))
        assertEquals(next, Policy.decode(Policy.encode(next)))
    }

    @Test fun applyNeverConfusesChangedSessionProfileModeRevisionOrOverlay() {
        val edited = requireNotNull(base.next(mapOf(Module.Ads to true)))
        for (binding in listOf(
                null, accepted.copy(session = "changed"), accepted.copy(base = edited),
                accepted.copy(route = route.copy(mode = Mode.ProxyOnly)),
                accepted.copy(route = route.copy(key = Policy.digest("same id, changed content"))),
                accepted.copy(route = route.copy(diagnosticAvailable = false)),
        )) assertNull(Policy.decide(review, binding, blank))
        assertNull(Policy.decide(review, accepted, Policy.Version("other")))
    }

    @Test fun stagedWriteCancelsWithoutChangingExistingRecordAndUndoIsCompareAndSwap() {
        val store = Policy.Store(directory)
        val choice = requireNotNull(Policy.decide(review, accepted, blank))
        assertEquals(blank, store.read())
        var calls = 0
        assertThrows(CancellationException::class.java) {
            store.replace(blank, choice) {
                if (++calls == 2) throw CancellationException()
                true
            }
        }
        assertEquals(blank, store.read())
        assertTrue(directory.listFiles().isNullOrEmpty())
        var revisionCheck = 0
        assertNull(store.replace(blank, choice) { ++revisionCheck == 1 })
        assertEquals(blank, store.read())
        val committed = requireNotNull(store.replace(blank, choice) { true })
        assertNull(store.replace(blank, null) { true })
        assertEquals(committed, store.read())
        val undone = requireNotNull(store.replace(committed, null) { true })
        assertNotEquals(committed.revision, undone.revision)
        assertNull(undone.choice)
        assertNull(store.replace(committed, choice) { true })
    }

    @Test fun retainedUndoOnlyOffersTheExactCurrentRouteSessionArchiveEpochAndCommit() {
        val store = Policy.Store(directory)
        val choice = requireNotNull(Policy.decide(review, accepted, blank))
        val committed = requireNotNull(store.replace(blank, choice) { true })
        val receipt = Policy.Saved(blank, committed, accepted)
        assertTrue(Policy.canOfferUndo(receipt, accepted.copy(), store.read()))
        assertFalse(Policy.canOfferUndo(receipt, null, committed))
        assertFalse(Policy.canOfferUndo(receipt, accepted, null))
        assertFalse(Policy.canOfferUndo(receipt, accepted.copy(session = "new request"), committed))
        assertFalse(Policy.canOfferUndo(receipt, accepted.copy(route = route.copy(key = Policy.digest("other"))), committed))
        val afterRestore = accepted.copy(base = base.copy(archiveEpoch = "archive changed"))
        assertEquals(accepted.base.encode(), afterRestore.base.encode())
        assertFalse(Policy.canOfferUndo(receipt, afterRestore, committed))
        val anotherWrite = requireNotNull(store.replace(committed, choice) { true })
        assertFalse(Policy.canOfferUndo(receipt, accepted, anotherWrite))
        assertNull(store.replace(receipt.committed, receipt.previous.choice) { true })
        assertEquals(anotherWrite, store.read())
    }

    @Test fun persistedChoiceCanBeReviewedAfterReopenOnlyForExactCurrentRouteAndRevision() {
        val store = Policy.Store(directory)
        val choice = requireNotNull(Policy.decide(review, accepted, blank))
        val version = requireNotNull(store.replace(blank, choice) { true })
        val reopenedBinding = accepted.copy(session = "new deliberate connection")
        val reopenedVersion = requireNotNull(Policy.Store(directory).read())
        val removal = requireNotNull(Policy.reviewRemoval(reopenedBinding, reopenedVersion))
        assertEquals(version, removal.previous)
        assertTrue(Policy.canRemove(removal, reopenedBinding, reopenedVersion))
        assertFalse(Policy.canRemove(removal, accepted, reopenedVersion))
        assertFalse(Policy.canRemove(removal, reopenedBinding, reopenedVersion.copy(revision = "another revision")))
        val unrelated = reopenedBinding.copy(route = route.copy(key = Policy.digest("other")))
        assertNull(Policy.reviewRemoval(unrelated, reopenedVersion))
        assertFalse(Policy.canRemove(removal, unrelated, reopenedVersion))
        val restored = requireNotNull(store.replace(reopenedVersion, null) {
            Policy.canRemove(removal, reopenedBinding, requireNotNull(store.read()))
        })
        assertNull(Policy.reviewRemoval(reopenedBinding, restored))
        assertEquals(base.values, Policy.savedValues(restored, reopenedBinding))
        assertFalse(Policy.canRemove(removal, reopenedBinding, restored))
    }

    @Test fun canRemoveAnInertSameRouteChoiceWithoutReactivatingItOrEditingManualValues() {
        val store = Policy.Store(directory)
        val choice = requireNotNull(Policy.decide(review, accepted, blank))
        val version = requireNotNull(store.replace(blank, choice) { true })
        val manual = requireNotNull(base.next(mapOf(Module.Udp443 to false)))
        val current = accepted.copy(base = manual)
        assertNull(Policy.active(version, current, true, true))
        assertEquals(manual.values, Policy.savedValues(version, current))

        val removal = requireNotNull(Policy.reviewRemoval(current, version))
        assertFalse(Policy.canRemove(removal, accepted, version))
        assertFalse(Policy.canRemove(removal, current.copy(session = "new request"), version))
        assertNull(Policy.reviewRemoval(current.copy(route = route.copy(mode = Mode.ProxyOnly)), version))
        assertNull(Policy.reviewRemoval(current.copy(route = route.copy(key = Policy.digest("changed"))), version))
        assertNull(Policy.reviewRemoval(current.copy(route = route.copy(diagnosticAvailable = false)), version))
        val removed = requireNotNull(store.replace(version, null) {
            Policy.canRemove(removal, current, requireNotNull(store.read()))
        })
        assertNull(removed.choice)
        assertNull(Policy.active(removed, accepted, true, true))
        assertEquals(manual.values, Policy.savedValues(removed, current))
    }

    @Test fun noDiagnosticOnMissingSocksAndPerformanceStaysOffAfterConfirmation() {
        val forbidden = accepted.copy(route = route.copy(diagnosticAvailable = false))
        assertNull(Policy.decide(review.copy(binding = forbidden, profile = Profile.Stability), forbidden, blank))
        assertTrue(requireNotNull(Policy.decide(review, accepted, blank)).values.postConnectCheck)
        val baselineReady = accepted.copy(base = ModulePreferenceRecord.legacy(Values(postConnectCheck = true)))
        val performance = review.copy(binding = baselineReady, profile = Profile.Performance)
        assertFalse(requireNotNull(Policy.decide(performance, baselineReady, blank)).values.postConnectCheck)
    }

    @Test fun malformedOrOversizedLocalDataIsNotTreatedAsEmpty() {
        assertNull(Policy.decode("1:x:-\n"))
        assertNull(Policy.decode("1:a8231e3d-2506-4710-a906-de969f857029:Vpn:raw-config:0:bad:0000\n"))
        // Exact version, explicit mode, lowercase hex, and bounded size.
        assertNull(Policy.decode("1:" + "0".repeat(220)))
    }
}
