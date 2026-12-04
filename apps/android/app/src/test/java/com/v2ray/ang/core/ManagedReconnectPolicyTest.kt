package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import com.v2ray.ang.core.ManagedReconnectPolicy as Policy

class ManagedReconnectPolicyTest {
    private fun target(profile: String, snapshot: String? = null) =
        Policy.Target(Policy.LocalId(profile), snapshot?.let { Policy.LocalId(it) })
    private val primary = target("selected-managed-profile")
    private val backup = target("allowed-fallback")
    private val known = target("another-allowed-fallback", "verified-snapshot-id")
    private val unknownSaved = target("unapproved", "not-an-approved-snapshot")
    private fun options(on: Boolean = true, failover: Boolean = true, last: Policy.Target? = known) =
        Policy.Options(on, failover, primary, listOf(backup, known), last)

    @Test fun noLossNoRetryAndDefaultOff() {
        for (enabled in listOf(false, true)) {
            val p = Policy()
            p.begin(11, options(on = enabled), Policy.Carrier.Unknown, 0)
            assertNull(p.claimDue(11, 60_000))
            assertEquals(if (enabled) Policy.Why.AwaitingTunnelLoss else Policy.Why.Disabled,
                p.signal(11, Policy.Signal.CarrierOnline, 60_000).reason)
            assertNull(p.claimDue(11, 90_000))
            val due = p.signal(11, Policy.Signal.TunnelLostConfirmed, 90_000).dueElapsedMs
            assertEquals(if (enabled) 91_000L else null, due)
        }
    }

    @Test fun capsBackoffAndUsesOnlyExactApprovedKnownGoodAndFallback() {
        val p = Policy()
        p.begin(1, options(), Policy.Carrier.Online, 100)
        val status = p.signal(1, Policy.Signal.TunnelLostConfirmed, 100)
        assertEquals(1_100L, status.dueElapsedMs)
        assertEquals(1_100L, p.signal(1, Policy.Signal.TunnelLostConfirmed, 700).dueElapsedMs)
        assertNull(p.claimDue(1, 1_099))
        val first = p.claimDue(1, 1_100)!!
        assertEquals(primary, first.target)
        assertEquals(Policy.Why.ResumePrimary, first.why)
        assertNull(p.claimDue(1, 10_000))
        assertEquals(12_000L, p.finished(first, Policy.Result.RetryableTransport, 10_000).dueElapsedMs)
        val second = p.claimDue(1, 12_000)!!
        assertEquals(known, second.target)
        assertEquals(Policy.Why.TryKnownGood, second.why)
        assertEquals(16_000L, p.finished(second, Policy.Result.RetryableTransport, 12_000).dueElapsedMs)
        val third = p.claimDue(1, 16_000)!!
        assertEquals(backup, third.target)
        assertEquals(Policy.Why.TryApprovedFallback, third.why)
        assertEquals(Policy.Why.Exhausted, p.finished(third, Policy.Result.RetryableTransport, 16_000).reason)
        p.signal(1, Policy.Signal.CarrierOffline, 17_000)
        p.signal(1, Policy.Signal.CarrierOnline, 18_000)
        assertNull(p.claimDue(1, 90_000))
    }

    @Test fun cannotUseUnapprovedSnapshotOrFailoverWithoutOptIn() {
        for (failover in listOf(false, true)) {
            val p = Policy()
            p.begin(1, options(failover = failover, last = unknownSaved), Policy.Carrier.Online, 0)
            p.signal(1, Policy.Signal.TunnelLostConfirmed, 0)
            p.finished(p.claimDue(1, 1_000)!!, Policy.Result.RetryableTransport, 1_000)
            val selected = p.claimDue(1, 3_000)!!
            assertEquals(if (failover) backup else primary, selected.target)
            assertNotEquals(unknownSaved, selected.target)
        }
    }

    @Test fun offlineAndUnknownDoNotDialAndRevokeInFlightWork() {
        val p = Policy()
        p.begin(1, options(), Policy.Carrier.Offline, 0)
        assertEquals(Policy.Why.CarrierUnavailable, p.signal(1, Policy.Signal.TunnelLostConfirmed, 0).reason)
        assertNull(p.claimDue(1, 30_000))
        assertEquals(31_000L, p.signal(1, Policy.Signal.CarrierOnline, 30_000).dueElapsedMs)
        val claimed = p.claimDue(1, 31_000)!!
        assertSame(claimed, p.signal(1, Policy.Signal.CarrierUnknown, 31_000).cancel)
        assertEquals(Policy.Why.Stale, p.finished(claimed, Policy.Result.TunnelVerified, 31_001).reason)
        assertNull(p.claimDue(1, 40_000))
        assertEquals(42_000L, p.signal(1, Policy.Signal.CarrierOnline, 40_000).dueElapsedMs)
        assertEquals(2, p.claimDue(1, 42_000)!!.number)
    }

    @Test fun authAndUnexpectedResultsNeverTriggerFallback() {
        for (failure in listOf(Policy.Result.Credentials, Policy.Result.Certificate, Policy.Result.Verification,
            Policy.Result.Quota, Policy.Result.InvalidConfiguration, Policy.Result.UnknownFailure)) {
            val p = Policy()
            p.begin(1, options(), Policy.Carrier.Online, 0)
            p.signal(1, Policy.Signal.TunnelLostConfirmed, 0)
            val first = p.claimDue(1, 1_000)!!
            assertNull(p.finished(first, failure, 1_001).dueElapsedMs)
            p.signal(1, Policy.Signal.TunnelLostConfirmed, 2_000)
            assertNull(p.claimDue(1, 50_000))
        }
    }

    @Test fun userStopAndScopeChangesVetoLateCompletionAndUseMonotonicTime() {
        val p = Policy()
        p.begin(1, options(), Policy.Carrier.Online, 2)
        assertEquals(Policy.Why.Stale, p.signal(1, Policy.Signal.TunnelLostConfirmed, 1).reason)
        p.signal(1, Policy.Signal.TunnelLostConfirmed, 2)
        val old = p.claimDue(1, 1_002)!!
        assertSame(old, p.userStop(1, 1_003).cancel)
        assertEquals(Policy.Why.Stale, p.finished(old, Policy.Result.RetryableTransport, 1_004).reason)
        assertEquals(Policy.Why.UserStopped, p.signal(1, Policy.Signal.TunnelLostConfirmed, 1_004).reason)
        assertNull(p.claimDue(1, 10_000))
        assertEquals(Policy.Why.Stale, p.begin(1, options(), Policy.Carrier.Online, 10_000).reason)
        assertEquals(Policy.Why.AwaitingTunnelLoss, p.begin(2, options(), Policy.Carrier.Online, 10_000).reason)
    }

    @Test fun historyBoundedAndMutatingCallerAllowlistCannotAuthorizeFallback() {
        val supplied = mutableListOf(known)
        val p = Policy()
        p.begin(1, Policy.Options(true, true, primary, supplied, unknownSaved), Policy.Carrier.Online, 0)
        supplied.clear()
        supplied.add(unknownSaved)
        p.signal(1, Policy.Signal.TunnelLostConfirmed, 0)
        p.finished(p.claimDue(1, 1000)!!, Policy.Result.RetryableTransport, 1000)
        assertEquals(known, p.claimDue(1, 3000)!!.target)
        for (i in 3001L..3200L) p.signal(1, Policy.Signal.CarrierUnknown, i)
        val history = p.decisionHistory()
        assertEquals(100, history.size)
        assertEquals(3200L, history.last().elapsedMs)
        assertFalse(history.toString().contains(known.profile.value))
        assertFalse(history.toString().contains(known.snapshot!!.value))
    }
}
