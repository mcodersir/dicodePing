package com.v2ray.ang.core

import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class AetherReadinessQueueTest {
    @Test fun readinessOutputIsDiscardedOnceProbeOwnsControl() = runBlocking {
        val output = Channel<String>(Channel.UNLIMITED)
        repeat(20_000) { assertTrue(output.trySend("old diagnostic line $it").isSuccess) }
        val result = AetherDelayTester.afterReady(output) {
            // Forwarder continues its external log relay, but its readiness queue holds nothing.
            repeat(20_000) { assertTrue(output.trySend("later diagnostic line $it").isFailure) }
            assertTrue(output.tryReceive().isClosed)
            37L
        }
        assertEquals(37L, result)
    }
}
