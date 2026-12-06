package com.v2ray.ang.core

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
                val start = System.nanoTime()
                val time = runBlocking {
                    withTimeout((ModuleCatalogData514.HealthTimeoutSeconds + 2) * 1_000L) {
                        ActiveRouteDiagnostic514.measure(server.localPort, "http://module.test/generate_204")
                    }
                }
                assertEquals(-1L, time)
                assertEquals(-1, disconnected.get(2, TimeUnit.SECONDS))
                val elapsed = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - start)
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
