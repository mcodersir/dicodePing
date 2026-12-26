package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class FoxQuotaEventGateTest {
    @Test fun identicalQuotaHeartbeatDoesNotWakeEncryptedStorageEvery15Seconds() {
        val gate = FoxQuotaEventGate()
        var applied = 0
        for (now in 0L until 3_600_000L step 15_000L) {
            if (gate.shouldApply("same quota", now)) { gate.applied("same quota", now); applied++ }
        }
        assertEquals(12, applied) // instead of 240; no effect on provider's quota checks
    }
    @Test fun everyChangeAndUnsuccessfulWriteIsRetriedWithoutDelay() {
        val gate = FoxQuotaEventGate()
        assertTrue(gate.shouldApply("quota A", 0))
        // No applied call after simulated storage failure.
        assertTrue(gate.shouldApply("quota A", 15_000))
        gate.applied("quota A", 15_000)
        assertFalse(gate.shouldApply("quota A", 30_000))
        assertTrue(gate.shouldApply("quota B", 30_000))
        gate.applied("quota B", 30_000)
        assertTrue(gate.shouldApply("quota B", 10)) // clock reset, reconcile safely
    }
    @Test fun aPartialStorageFailureRetainsPendingSyncUntilSubscriptionSucceeds() {
        val gate = FoxQuotaEventGate()
        assertEquals(true, gate.begin("quota A", 0))
        // Account vault succeeded, but subscription was absent/refused; no applied acknowledgement.
        assertEquals(true, gate.begin("quota A", 15_000))
        gate.applied("quota A", 15_000)
        assertNull(gate.begin("quota A", 30_000))
        assertEquals(false, gate.begin("quota A", 315_000)) // unchanged periodic read
        // A periodic reconciliation may also fail after a partial external change.
        assertEquals(true, gate.begin("quota A", 330_000))
        gate.applied("quota A", 330_000)
        assertEquals(true, gate.begin("quota B", 345_000))
        gate.applied("quota B", 345_000)
        assertNull(gate.begin("quota B", 360_000))
    }
}
