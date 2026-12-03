package com.v2ray.ang.ui.settings

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class MockGpsSessionTest {
    private class Backend : MockGpsBackend {
        val actions = mutableListOf<String>()
        var canInstall = true
        var canPublish = true
        var canRemove = true
        override fun install() {
            actions += "install"
            if (!canInstall) throw SecurityException()
        }
        override fun publish(point: MockGpsPoint) {
            actions += "publish"
            check(canPublish)
        }
        override fun remove() {
            actions += "remove"
            check(canRemove)
        }
    }

    private val point = MockGpsPoint.parse("35.7", "51.4")!!

    @Test
    fun acceptsLocalizedCoordinatesAndRejectsBadBounds() {
        assertEquals(point, MockGpsPoint.parse("۳۵٫۷", "٥١٫٤"))
        assertNotNull(MockGpsPoint.parse("−90", "180"))
        listOf("", "90.1", "NaN", "Infinity", "0x0.0p0").forEach {
            assertNull(MockGpsPoint.parse(it, "0"))
        }
        assertNull(MockGpsPoint.parse("0", "-181"))
    }

    @Test
    fun blockedPermissionDoesNotPublishOrRemoveAnything() {
        val backend = Backend().apply { canInstall = false }
        val session = MockGpsSession(backend)
        assertEquals(MockGpsSession.Result.SelectApp, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(listOf("install"), backend.actions)
    }

    @Test
    fun failedInitialPublishRollsBackProvider() {
        val backend = Backend().apply { canPublish = false }
        val session = MockGpsSession(backend)
        assertEquals(MockGpsSession.Result.Unavailable, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        assertEquals(listOf("install", "publish", "remove"), backend.actions)
    }

    @Test
    fun stopIsIdempotentAndDoesNotPublishAgain() {
        val backend = Backend()
        val session = MockGpsSession(backend)
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(MockGpsSession.Result.Started, session.refresh())
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        assertEquals(listOf("install", "publish", "publish", "remove"), backend.actions)
    }

    @Test
    fun cleanupFailureDoesNotPublishAndCanBeRetried() {
        val backend = Backend().apply { canRemove = false }
        val session = MockGpsSession(backend)
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(MockGpsSession.Result.CleanupRequired, session.stop())
        assertEquals(MockGpsSession.Result.CleanupRequired, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        backend.canRemove = true
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(listOf("install", "publish", "remove", "remove"), backend.actions)
    }
}
