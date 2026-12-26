package com.v2ray.ang.service

import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class ProbeEventGateTest {
    @Test fun cancelRejectsLateEffectsAndAcknowledgesOnlyAfterAdmittedStorageCompletes() {
        val gate = ProbeEventGate()
        val entered = CountDownLatch(1)
        val release = CountDownLatch(1)
        val terminated = CountDownLatch(1)
        val stored = AtomicBoolean(false)
        val stopped = AtomicBoolean(false)
        val executor = Executors.newSingleThreadExecutor()
        try {
            val work = executor.submit<Boolean> {
                gate.deliver {
                    entered.countDown()
                    check(release.await(5, TimeUnit.SECONDS))
                    stored.set(true)
                }
            }
            assertTrue(entered.await(5, TimeUnit.SECONDS))
            assertTrue(gate.terminate(stop = { stopped.set(true) }) {
                assertTrue(stored.get())
                terminated.countDown()
            })
            assertTrue(stopped.get())
            assertEquals(1L, terminated.count)
            assertFalse(gate.deliver { error("late write after cancel") })
            assertFalse(gate.terminate { error("duplicate terminal signal") })
            release.countDown()
            assertTrue(work.get(5, TimeUnit.SECONDS))
            assertTrue(terminated.await(5, TimeUnit.SECONDS))
        } finally {
            release.countDown()
            executor.shutdownNow()
        }
    }
    @Test fun finishWinsExactlyOnceAndAClosedBatchCannotWrite() {
        val gate = ProbeEventGate()
        val events = mutableListOf<String>()
        assertTrue(gate.deliver { events.add("stored") })
        assertTrue(gate.terminate { events.add("finished") })
        assertFalse(gate.deliver { events.add("late") })
        assertFalse(gate.terminate { events.add("cancelled") })
        assertEquals(listOf("stored", "finished"), events)
    }
}
