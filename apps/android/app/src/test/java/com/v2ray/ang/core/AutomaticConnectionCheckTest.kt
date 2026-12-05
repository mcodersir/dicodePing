package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNotEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class AutomaticConnectionCheckTest {
    @Test
    fun onlyClaimsFirstReadyEventForCurrentConnection() {
        val check = AutomaticConnectionCheck()
        assertFalse(check.claimReady("old", current = false))
        assertTrue(check.claimReady("first", current = true))
        assertFalse(check.claimReady("first", current = true))
        assertTrue(check.claimReady("second", current = true))
        assertFalse(check.claimReady("first", current = false))
        assertFalse(check.claimReady("second", current = true))
    }

    @Test
    fun claimIsConsumedBeforeTheCallerReadsConsent() {
        val check = AutomaticConnectionCheck()
        assertTrue(check.claimReady("first", current = true))
        assertFalse(check.claimReady("first", current = true))
        assertFalse(check.claimReady("", current = true))
        assertTrue(check.claimReady("second", current = true))
    }

    @Test
    fun requestIdsAreUniqueAndKeepTheirAutomaticConnectionVersion() {
        val generation = DaemonAutomaticCheckAdmission().begin()
        val id = AutomaticConnectionCheck.requestId("connection", generation)
        val next = AutomaticConnectionCheck.requestId("connection", generation)
        assertNotEquals(id, next)
        assertEquals("connection", AutomaticConnectionCheck.requestVersion(id))
        assertEquals(generation, AutomaticConnectionCheck.requestGeneration(id))
        assertNull(AutomaticConnectionCheck.requestVersion("manual-test"))
        assertNull(AutomaticConnectionCheck.requestGeneration("manual-test"))
        // Old automatic IDs must still be classified as automatic, never as manual.
        val legacy = "automatic-connection:connection:00000000-0000-0000-0000-000000000001"
        assertEquals("connection", AutomaticConnectionCheck.requestVersion(legacy))
        assertNull(AutomaticConnectionCheck.requestGeneration(legacy))
        assertNull(AutomaticConnectionCheck.requestGeneration(id + ":extra"))
    }

    @Test
    fun onlyAReadyCurrentGenerationCanBeClaimedOnce() {
        val gate = DaemonAutomaticCheckAdmission()
        val first = gate.begin()
        assertFalse(gate.claim(first))
        assertEquals(first, gate.markReady(first))
        assertFalse(gate.claim(null))
        assertTrue(gate.claim(first))
        assertFalse(gate.claim(first))
        assertTrue(gate.isCurrent(first))
        val next = gate.begin()
        assertNotEquals(first, next)
        assertNull(gate.markReady(first))
        assertFalse(gate.claim(first))
        assertFalse(gate.claim(next))
        gate.invalidate(first) // Old teardown may not invalidate the replacement.
        assertEquals(next, gate.markReady(next))
        val replay = AutomaticConnectionCheck.requestId("same-intent", first)
        assertFalse(gate.claim(AutomaticConnectionCheck.requestGeneration(replay)))
        assertTrue(gate.claim(next))
    }

    @Test
    fun invalidatedReadyAndPendingResultFailClosedAfterStopAndReload() {
        val gate = DaemonAutomaticCheckAdmission()
        val stopped = gate.begin()
        gate.markReady(stopped)
        gate.invalidate()
        assertFalse(gate.claim(stopped))
        assertNull(gate.markReady(stopped))
        val reloaded = gate.begin()
        gate.markReady(reloaded)
        assertTrue(gate.claim(reloaded))
        gate.invalidate()
        assertFalse(gate.isCurrent(reloaded))
        assertFalse(gate.claim(reloaded))
    }
}
