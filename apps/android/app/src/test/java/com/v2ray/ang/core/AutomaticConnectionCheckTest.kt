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
        val id = AutomaticConnectionCheck.requestId("connection")
        val next = AutomaticConnectionCheck.requestId("connection")
        assertNotEquals(id, next)
        assertEquals("connection", AutomaticConnectionCheck.requestVersion(id))
        assertNull(AutomaticConnectionCheck.requestVersion("manual-test"))
    }
}
