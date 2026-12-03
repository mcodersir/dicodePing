package com.v2ray.ang.ui.shortcuts

import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class ShortcutLaunchGateTest {
    @Test
    fun deniedOrStaleConsentNeverResumesAnAction() {
        assertFalse(ShortcutLaunchGate.acceptedConsent(false, true))
        assertFalse(ShortcutLaunchGate.acceptedConsent(true, false))
        assertTrue(ShortcutLaunchGate.acceptedConsent(true, true))
    }

    @Test
    fun onlyAVisibleCurrentNonRootRequestMayCheckPermission() {
        val unexpected = { error("Do not check consent for an ineligible action") }
        assertFalse(ShortcutLaunchGate.canDispatch(false, true, false, unexpected))
        assertFalse(ShortcutLaunchGate.canDispatch(true, false, false, unexpected))
        assertFalse(ShortcutLaunchGate.canDispatch(true, true, true, unexpected))
    }

    @Test
    fun evenAfterEarlierApprovalOrAnAsyncRestartConsentCanBeRevoked() {
        var requiresConsent = false
        val checkConsent = { requiresConsent }
        assertTrue(ShortcutLaunchGate.canDispatch(true, true, false, checkConsent))
        requiresConsent = true
        assertFalse(ShortcutLaunchGate.canDispatch(true, true, false, checkConsent))
    }
}
