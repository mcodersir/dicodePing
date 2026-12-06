package com.v2ray.ang.handler

import com.sun.net.httpserver.HttpServer
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertSame
import org.junit.jupiter.api.Test
import java.net.InetSocketAddress
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

class WebDavRedirectsTest {
    @Test
    fun onlySameHttpsOriginReceivesExistingAuthorization() {
        val request = Request.Builder().url("https://backup.invalid/dav/backup.zip")
            .header("Authorization", "Synthetic marker").build()
        val accepted = WebDavRedirects.nextRequest(request, request, 301, "https://BACKUP.invalid:443/archive")!!
        assertEquals("https://backup.invalid/archive", accepted.url.toString())
        assertEquals("Synthetic marker", accepted.header("Authorization"))
        for (location in listOf(
            "http://backup.invalid/archive", "https://other.invalid/archive",
            "https://backup.invalid:444/archive", "//other.invalid/archive",
            "https://x:y@backup.invalid/archive", "file:///archive",
        )) {
            assertNull(WebDavRedirects.nextRequest(request, request, 307, location))
        }
    }

    @Test
    fun aRedirectCannotTurnABackupWriteIntoGet() {
        val body = "local synthetic marker".toRequestBody()
        val put = Request.Builder().url("https://backup.invalid/dav/backup.zip").put(body).build()
        val mkcol = Request.Builder().url("https://backup.invalid/dav/new").method("MKCOL", null).build()
        for (code in listOf(301, 302, 303)) {
            assertNull(WebDavRedirects.nextRequest(put, put, code, "/archive"))
            assertNull(WebDavRedirects.nextRequest(mkcol, mkcol, code, "/archive"))
        }
        for (code in listOf(307, 308)) {
            val next = WebDavRedirects.nextRequest(put, put, code, "/archive")!!
            assertEquals("PUT", next.method)
            assertSame(body, next.body)
            assertEquals("MKCOL", WebDavRedirects.nextRequest(mkcol, mkcol, code, "/archive")?.method)
        }
    }

    @Test
    fun explicitLocalHttpStillWorksAndCrossOriginDoesNotReceiveRequest() {
        val entry = server()
        val other = server()
        try {
            val seen = AtomicReference<Triple<String, String?, String>>()
            val outOfOrigin = AtomicInteger()
            other.createContext("/") { exchange ->
                outOfOrigin.incrementAndGet()
                exchange.sendResponseHeaders(204, -1)
                exchange.close()
            }
            entry.createContext("/put") { exchange ->
                exchange.requestBody.readBytes()
                exchange.responseHeaders.add("Location", "/good")
                exchange.sendResponseHeaders(307, -1)
                exchange.close()
            }
            entry.createContext("/good") { exchange ->
                val body = exchange.requestBody.readBytes().decodeToString()
                seen.set(Triple(exchange.requestMethod, exchange.requestHeaders.getFirst("Authorization"), body))
                exchange.sendResponseHeaders(204, -1)
                exchange.close()
            }
            entry.createContext("/redirect") { exchange ->
                exchange.responseHeaders.add("Location", "http://127.0.0.1:${other.address.port}/")
                exchange.sendResponseHeaders(307, -1)
                exchange.close()
            }
            val client = OkHttpClient.Builder().callTimeout(5, TimeUnit.SECONDS)
                .followRedirects(false).followSslRedirects(false).addInterceptor(WebDavRedirects).build()
            val base = "http://127.0.0.1:${entry.address.port}"
            val put = Request.Builder().url("$base/put").header("Authorization", "Synthetic marker")
                .put("test data".toRequestBody()).build()
            client.newCall(put).execute().use { assertEquals(204, it.code) }
            assertEquals(Triple("PUT", "Synthetic marker", "test data"), seen.get())
            val refused = put.newBuilder().url("$base/redirect").build()
            client.newCall(refused).execute().use { assertEquals(307, it.code) }
            assertEquals(0, outOfOrigin.get())
        } finally {
            entry.stop(0)
            other.stop(0)
        }
    }

    private fun server(): HttpServer = HttpServer.create(InetSocketAddress("127.0.0.1", 0), 0).apply { start() }
}
