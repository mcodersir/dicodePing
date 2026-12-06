package com.v2ray.ang.core

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.io.DataInputStream
import java.io.InputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.CompletableFuture
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Real loopback SOCKS fixture; it does not connect upstream or perform DNS. */
class ActiveRouteDiagnostic514Test {
    private fun readHeader(stream: InputStream) {
        var lineLength = 0
        repeat(8_192) {
            when (stream.read()) {
                -1 -> error("EOF before HTTP request headers")
                10 -> {
                    if (lineLength == 0) return
                    lineLength = 0
                }
                13 -> Unit
                else -> lineLength++
            }
        }
        error("oversized request header")
    }

    private fun accept(server: ServerSocket): Socket {
        val socket = server.accept()
        socket.soTimeout = 2_500
        val input = DataInputStream(socket.getInputStream())
        val output = socket.getOutputStream()
        assertEquals(5, input.readUnsignedByte())
        val methods = ByteArray(input.readUnsignedByte())
        input.readFully(methods)
        assertTrue(methods.contains(0))
        output.write(byteArrayOf(5, 0))
        output.flush()
        assertEquals(5, input.readUnsignedByte())
        assertEquals(1, input.readUnsignedByte())
        assertEquals(0, input.readUnsignedByte())
        assertEquals(3, input.readUnsignedByte()) // Domain travels through SOCKS, no local target DNS.
        val hostname = ByteArray(input.readUnsignedByte())
        input.readFully(hostname)
        assertEquals("module.test", hostname.decodeToString())
        assertEquals(80, input.readUnsignedShort())
        output.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
        output.flush()
        readHeader(input)
        return socket
    }

    private fun readyDiagnostic(life: AndroidModuleLifecycle514, generation: String, port: Int) {
        val scope = AndroidManagedModules.Scope(0L, AndroidManagedModules.Mode.Vpn,
            AndroidManagedModules.PathKind.GeneratedXray, blockRouteAvailable = true)
        val evidence = AndroidModuleLifecycle514.Evidence(scope, AndroidManagedModules.Values(postConnectCheck = true))
        life.begin(generation)
        life.configure(generation, evidence, port)
        assertTrue(life.ready(generation))
    }

    @Test fun aRevokedGenerationCannotAddHistoryEvenIfItsOwnedRequestFinished() {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
            server.soTimeout = 2_500
            val life = AndroidModuleLifecycle514 { 0L }
            readyDiagnostic(life, "old", server.localPort)
            val ticket = requireNotNull(life.claim("old"))
            val port = requireNotNull(life.start(ticket, true))
            val admitted = CompletableDeferred<Unit>()
            val allowResponse = CompletableFuture<Unit>()
            val executor = Executors.newSingleThreadExecutor()
            try {
                val worker = executor.submit {
                    accept(server).use {
                        admitted.complete(Unit)
                        allowResponse.get(2, TimeUnit.SECONDS)
                        it.getOutputStream().write(
                            "HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n".encodeToByteArray(),
                        )
                    }
                }
                val time = runBlocking {
                    withTimeout(3_000) {
                        val request = async { ActiveRouteDiagnostic514.measure(port, "http://module.test/generate_204") }
                        admitted.await()
                        life.invalidate("old")
                        readyDiagnostic(life, "new", server.localPort)
                        allowResponse.complete(Unit)
                        request.await()
                    }
                }
                worker.get(2, TimeUnit.SECONDS)
                assertTrue(time > 0L)
                assertFalse(life.finishMeasurement(ticket, time, time))
                assertFalse(life.finishCancelled(ticket))
                assertEquals(emptyList<AndroidModuleStatus514.Check>(), life.snapshot().recentChecks)
                assertTrue(life.history().isEmpty())
            } finally {
                executor.shutdownNow()
            }
        }
    }

    @Test fun refusingOwnedSocksCannotSendTheRequestDirectlyToTheDestination() {
        val loopback = InetAddress.getByName("127.0.0.1")
        ServerSocket(0, 1, loopback).use { http ->
            ServerSocket(0, 1, loopback).use { socks ->
                socks.soTimeout = 2_500
                val executor = Executors.newSingleThreadExecutor()
                try {
                    val refused = executor.submit {
                        socks.accept().use { socket ->
                            socket.soTimeout = 2_500
                            val input = DataInputStream(socket.getInputStream())
                            assertEquals(5, input.readUnsignedByte())
                            input.readFully(ByteArray(input.readUnsignedByte()))
                            socket.getOutputStream().write(byteArrayOf(5, -1)) // No acceptable SOCKS method.
                        }
                    }
                    val result = runBlocking {
                        withTimeout(3_000) {
                            ActiveRouteDiagnostic514.measure(socks.localPort,
                                "http://127.0.0.1:${http.localPort}/generate_204")
                        }
                    }
                    refused.get(2, TimeUnit.SECONDS)
                    assertEquals(-1L, result)
                    http.soTimeout = 150
                    assertThrows(java.net.SocketTimeoutException::class.java) { http.accept().close() }
                } finally {
                    executor.shutdownNow()
                }
            }
        }
    }

    @Test fun followsNoRedirectAndMeasuresOnlyThroughLocalListener() {
        for ((status, expected) in listOf("204 No Content" to true, "302 Found" to false)) {
            ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
                server.soTimeout = 2_500
                val worker = Executors.newSingleThreadExecutor()
                try {
                    val response = worker.submit {
                        accept(server).use {
                            it.getOutputStream().write(
                                "HTTP/1.1 ${status}\r\nContent-Length: 0\r\nLocation: http://redirect.invalid/\r\nConnection: close\r\n\r\n"
                                    .encodeToByteArray(),
                            )
                        }
                    }
                    val time = runBlocking {
                        withTimeout(3_000) {
                            ActiveRouteDiagnostic514.measure(server.localPort, "http://module.test/generate_204")
                        }
                    }
                    response.get(3, TimeUnit.SECONDS)
                    assertEquals(expected, time >= 0L)
                } finally {
                    worker.shutdownNow()
                }
            }
        }
    }

    @Test fun timeoutStopsAnOwnedStalledRouteWithinBudget() {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
            server.soTimeout = 2_500
            val worker = Executors.newSingleThreadExecutor()
            try {
                val disconnected = worker.submit<Int> {
                    accept(server).use {
                        it.soTimeout = (ModuleCatalogData514.HealthTimeoutSeconds + 2) * 1_000
                        it.getInputStream().read()
                    }
                }
                val life = AndroidModuleLifecycle514 { 0L }
                readyDiagnostic(life, "stalled", server.localPort)
                val ticket = requireNotNull(life.claim("stalled"))
                val port = requireNotNull(life.start(ticket, true))
                val start = System.nanoTime()
                val time = runBlocking {
                    withTimeout((ModuleCatalogData514.HealthTimeoutSeconds + 2) * 1_000L) {
                        ActiveRouteDiagnostic514.measure(port, "http://module.test/generate_204")
                    }
                }
                assertEquals(-1L, time)
                assertEquals(-1, disconnected.get(2, TimeUnit.SECONDS))
                val elapsed = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start)
                assertTrue(life.finishMeasurement(ticket, time, elapsed))
                assertFalse(life.finishMeasurement(ticket, 37, elapsed))
                assertEquals(listOf(AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult)),
                    life.snapshot().recentChecks)
                assertTrue(elapsed in (ModuleCatalogData514.HealthTimeoutSeconds * 1_000L - 750L)..
                    (ModuleCatalogData514.HealthTimeoutSeconds * 1_000L + 1_500L))
            } finally {
                worker.shutdownNow()
            }
        }
    }

    @Test fun cancelClosesStalledInFlightRequest() {
        ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { server ->
            server.soTimeout = 2_500
            val worker = Executors.newSingleThreadExecutor()
            val received = CompletableFuture<Unit>()
            try {
                val disconnected = worker.submit<Int> {
                    accept(server).use {
                        received.complete(Unit)
                        it.getInputStream().read()
                    }
                }
                runBlocking {
                    withTimeout(3_000) {
                        val probe = async { ActiveRouteDiagnostic514.measure(server.localPort, "http://module.test/generate_204") }
                        kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { received.get(2, TimeUnit.SECONDS) }
                        probe.cancelAndJoin()
                    }
                }
                assertEquals(-1, disconnected.get(2, TimeUnit.SECONDS))
            } finally {
                worker.shutdownNow()
            }
        }
    }
}
