package com.v2ray.ang.core

import androidx.test.ext.junit.runners.AndroidJUnit4
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.Closeable
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import kotlin.concurrent.thread

@RunWith(AndroidJUnit4::class)
class FoxAutomaticWarpOwnerTest {
    private val authority = "fox.test.invalid:443"
    private val socket = "dicode-fox-stream-f836fcb0-25bd-4eb6-a3d3-f7f15976d344"
    private fun event(pid: Any = 8081, host: String = authority, ip: String = "192.0.2.1") =
        JSONObject().put("ok", true).put("event", "owned_warp_open").put("child_pid", pid)
            .put("fox_authority", host).put("fox_literal", ip)

    @Test fun exactPrivateHandoffOnlyOnce() {
        val closes = AtomicInteger()
        val owner = FoxAutomaticWarpOwner(setOf(authority), 8001, 20001) { pid, host, ip ->
            assertEquals(8081, pid)
            assertEquals(authority, host)
            assertEquals("192.0.2.1", ip)
            FoxAutomaticWarpOwner.Handoff(socket, Closeable { closes.incrementAndGet() })
        }
        owner.use {
            val reply = it.prepare(event())
            assertEquals(6, reply.length())
            assertEquals("owned_warp_handoff", reply.getString("operation"))
            assertTrue(reply.getBoolean("ready"))
            assertEquals("android-unix", reply.getString("channel"))
            assertEquals(socket, reply.getString("socket_name"))
            assertEquals(8001, reply.getInt("owner_pid"))
            assertEquals(20001, reply.getInt("owner_uid"))
            assertFalse(it.prepare(event()).getBoolean("ready"))
        }
        owner.close()
        assertEquals(1, closes.get())
    }

    @Test fun badPeerClaimsOrDestinationNeverLaunch() {
        for (request in listOf(event(pid = "8081"), event(pid = 8001), event(pid = 0),
            event(host = "other.test.invalid:443"), event(ip = "example.invalid"), event(ip = "fe80::1%wlan0"))) {
            FoxAutomaticWarpOwner(setOf(authority), 8001, 20001) { _, _, _ ->
                throw AssertionError("Invalid request reached provider")
            }.use {
                val reply = it.prepare(request)
                assertFalse(reply.getBoolean("ready"))
                assertEquals(2, reply.length())
                assertFalse(it.prepare(event()).getBoolean("ready"))
            }
        }
    }

    @Test fun cancellationDuringLaunchDisposesLateProviderWithoutPublishingName() {
        val launching = CountDownLatch(1)
        val proceed = CountDownLatch(1)
        val closes = AtomicInteger()
        val reply = AtomicReference<JSONObject>()
        val owner = FoxAutomaticWarpOwner(setOf(authority), 8001, 20001) { _, _, _ ->
            launching.countDown()
            check(proceed.await(5, TimeUnit.SECONDS))
            FoxAutomaticWarpOwner.Handoff(socket, Closeable { closes.incrementAndGet() })
        }
        val worker = thread(isDaemon = true) { reply.set(owner.prepare(event())) }
        try {
            assertTrue(launching.await(5, TimeUnit.SECONDS))
            owner.close()
        } finally {
            proceed.countDown()
            worker.join(5000)
        }
        assertFalse(worker.isAlive)
        assertFalse(reply.get().getBoolean("ready"))
        assertEquals(2, reply.get().length())
        assertEquals(1, closes.get())
    }
}
