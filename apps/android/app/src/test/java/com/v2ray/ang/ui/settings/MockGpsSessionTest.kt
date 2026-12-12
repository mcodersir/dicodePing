package com.v2ray.ang.ui.settings

import com.google.gson.JsonParser
import com.v2ray.ang.core.AndroidModuleCatalogPolicy514
import com.v2ray.ang.core.ModuleCatalogData514
import com.v2ray.ang.handler.SpeedtestManager
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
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

    private fun MockGpsSession.start(point: MockGpsPoint, duration: MockGpsDuration = MockGpsDuration.default) =
        startExplicitly(point, duration, isForeground = true)

    @Test
    fun onlyForegroundExplicitStartReachesTheProviderForAnEligibleCatalog() {
        val backend = Backend()
        val session = MockGpsSession(backend) { 0L }
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val row = root.getAsJsonArray("modules").first { it.asJsonObject.get("id").asString == "location_fixture" }
            .asJsonObject
        // A catalog entry claiming no developer-only constraint must fail closed.
        row.getAsJsonArray("permissions").remove(0)
        val invalid = AndroidModuleCatalogPolicy514.fromJson(root.toString())
        assertEquals(MockGpsSession.Result.Unavailable,
            session.startExplicitly(point, MockGpsDuration.default, isForeground = true, catalog = invalid))
        assertEquals(MockGpsSession.Result.Unavailable,
            session.startExplicitly(point, MockGpsDuration.default, isForeground = false))
        assertEquals(emptyList<String>(), backend.actions)
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(listOf("install", "publish", "remove"), backend.actions)
    }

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
        val session = MockGpsSession(backend) { 0L }
        assertEquals(MockGpsSession.Result.SelectApp, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(listOf("install"), backend.actions)
    }

    @Test
    fun failedInitialPublishRollsBackProvider() {
        val backend = Backend().apply { canPublish = false }
        val session = MockGpsSession(backend) { 0L }
        assertEquals(MockGpsSession.Result.Unavailable, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        assertEquals(listOf("install", "publish", "remove"), backend.actions)
    }

    @Test
    fun stopIsIdempotentAndDoesNotPublishAgain() {
        val backend = Backend()
        val session = MockGpsSession(backend) { 0L }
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
        val session = MockGpsSession(backend) { 0L }
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(MockGpsSession.Result.CleanupRequired, session.stop())
        assertEquals(MockGpsSession.Result.CleanupRequired, session.start(point))
        assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        backend.canRemove = true
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(listOf("install", "publish", "remove", "remove"), backend.actions)
    }

    @Test
    fun onlyBoundedDurationsAreAvailableAndFiveMinutesIsDefault() {
        assertEquals(listOf(1, 5, 15), MockGpsDuration.entries.map { it.minutes })
        val backend = Backend()
        val session = MockGpsSession(backend) { 200L }
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(300_000L, session.remainingMillis())
        assertEquals(300L, session.remainingSeconds())
    }

    @Test
    fun expiryUsesElapsedTimeAndNeverPublishesAtTheDeadline() {
        for (duration in MockGpsDuration.entries) {
            var elapsed = 150_000L
            val backend = Backend()
            val session = MockGpsSession(backend) { elapsed }
            assertEquals(MockGpsSession.Result.Started, session.start(point, duration))
            elapsed += duration.millis - 1L // UI may wake after a long scheduling delay.
            assertEquals(1L, session.remainingMillis())
            assertEquals(1L, session.remainingSeconds())
            assertEquals(MockGpsSession.Result.Started, session.refresh())
            elapsed++
            assertEquals(MockGpsSession.Result.Expired, session.refresh())
            assertEquals(0L, session.remainingMillis())
            assertEquals(0L, session.remainingSeconds())
            assertEquals(listOf("install", "publish", "publish", "remove"), backend.actions)
            assertEquals(MockGpsSession.Result.Stopped, session.refresh())
        }
    }

    @Test
    fun expiryDoesNotClaimSuccessWhenProviderRemovalFailed() {
        var elapsed = 0L
        val backend = Backend()
        val session = MockGpsSession(backend) { elapsed }
        assertEquals(MockGpsSession.Result.Started, session.start(point, MockGpsDuration.OneMinute))
        backend.canRemove = false
        elapsed += 70_000L
        assertEquals(MockGpsSession.Result.CleanupRequired, session.refresh())
        assertEquals(0L, session.remainingSeconds())
        assertEquals(MockGpsSession.Result.CleanupRequired, session.start(point))
        assertEquals(listOf("install", "publish", "remove"), backend.actions)
        backend.canRemove = true
        assertEquals(MockGpsSession.Result.Stopped, session.stop())
        assertEquals(MockGpsSession.Result.Started, session.start(point))
        assertEquals(300L, session.remainingSeconds())
    }

    @Test
    fun resolvesExitIpCoordinatesAndCountryFallbackAndBuildsWebViewScript() {
        assertEquals(MockGpsMode.CUSTOM, MockGpsMode.fromStored(null))
        assertEquals(MockGpsMode.EXIT_IP, MockGpsMode.fromStored("exit_ip"))

        val exact = MockGpsController.resolveCoordinatesFromEndpoint(
            SpeedtestManager.RemoteEndpointInfo("DE", "203.0.113.10", 52.52, 13.405, "Berlin")
        )
        assertNotNull(exact)
        assertEquals(52.52, exact!!.first.latitude, 0.0001)
        assertEquals(13.405, exact.first.longitude, 0.0001)
        assertEquals("Berlin, DE", exact.second)

        val fallback = MockGpsController.resolveCoordinatesFromEndpoint(
            SpeedtestManager.RemoteEndpointInfo("NL", "203.0.113.20")
        )
        assertNotNull(fallback)
        assertEquals("NL", fallback!!.second)

        val script = MockGpsWebViewHook.buildGeolocationOverrideScript(exact.first)
        assertTrue(script.contains("navigator"))
        assertTrue(script.contains("52.52"))
        assertTrue(script.contains("13.405"))
    }
}
