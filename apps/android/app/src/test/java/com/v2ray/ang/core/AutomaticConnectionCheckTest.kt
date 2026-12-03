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
        assertFalse(check.claimReady("old", enabled = true, current = false))
        assertTrue(check.claimReady("first", enabled = true, current = true))
        assertFalse(check.claimReady("first", enabled = true, current = true))
        assertTrue(check.claimReady("second", enabled = true, current = true))
    }

    @Test
    fun disabledStartDoesNotRunWhenTheSameConnectionReloads() {
        val check = AutomaticConnectionCheck()
        assertFalse(check.claimReady("first", enabled = false, current = true))
        assertFalse(check.claimReady("first", enabled = true, current = true))
        assertFalse(check.claimReady("", enabled = true, current = true))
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
