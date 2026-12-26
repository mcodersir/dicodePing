package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class FoxLiveSessionTest {
    private val first = "a".repeat(32)
    private val running = "b".repeat(32)
    private val session = FoxLiveSession(running, "active-profile", "DE")

    @Test fun openingPanelPrefersDaemonAccountEvenWhenItIsNotFirst() {
        val restored = FoxLiveSession.decode(session.encode())
        assertEquals(session, restored)
        assertEquals(running, FoxLiveSession.preferredAccount(listOf(first, running), null, restored))
        assertEquals(running, FoxLiveSession.preferredAccount(listOf(first, running), first, restored))
    }

    @Test fun stoppedSessionDoesNotOverrideAccountSelection() {
        assertNull(FoxLiveSession.decode(null))
        assertEquals(first, FoxLiveSession.preferredAccount(listOf(running, first), first, null))
        assertEquals(first, FoxLiveSession.preferredAccount(listOf(first), running, session))
        assertNull(FoxLiveSession.preferredAccount(emptyList(), first, session))
    }

    @Test fun malformedIdentityIsNeverTreatedAsLive() {
        assertNull(FoxLiveSession.decode("bad\nprofile\nDE".encodeToByteArray()))
        assertNull(FoxLiveSession.decode("$running\n\nDE".encodeToByteArray()))
        assertNull(FoxLiveSession.decode("$running\nprofile\nunknown".encodeToByteArray()))
    }
}
