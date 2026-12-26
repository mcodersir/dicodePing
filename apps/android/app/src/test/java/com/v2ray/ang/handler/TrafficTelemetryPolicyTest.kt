package com.v2ray.ang.handler

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class TrafficTelemetryPolicyTest {
    @Test fun startOrReloadWithScreenAlreadyOffNeverStartsDisplayPolling() {
        assertFalse(TrafficTelemetryPolicy.shouldPoll(true, false))
        assertTrue(TrafficTelemetryPolicy.shouldPoll(true, true))
        assertTrue(TrafficTelemetryPolicy.shouldPoll(true, null)) // conservative fallback
        assertFalse(TrafficTelemetryPolicy.shouldPoll(false, true))
    }
    @Test fun idleHourPublishesOnceAndEveryTrafficChangeIsImmediate() {
        var previous: Pair<Long, Long>? = null
        var publishes = 0
        repeat(3_600) {
            val current = 0L to 0L
            if (TrafficTelemetryPolicy.shouldPublish(previous, current)) { publishes++; previous = current }
        }
        assertEquals(1, publishes)
        listOf(20L to 0L, 20L to 100L, 800L to 900L).forEach { changed ->
            assertTrue(TrafficTelemetryPolicy.shouldPublish(previous, changed))
            previous = changed
        }
        assertFalse(TrafficTelemetryPolicy.shouldPublish(previous, previous!!))
        assertEquals(1_000L, TrafficTelemetryPolicy.QUERY_INTERVAL_MS)
    }
}
