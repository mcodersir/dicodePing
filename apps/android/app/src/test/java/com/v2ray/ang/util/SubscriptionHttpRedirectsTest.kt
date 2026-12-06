package com.v2ray.ang.util

import com.v2ray.ang.dto.UrlContentRequest
import okhttp3.Credentials
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

class SubscriptionHttpRedirectsTest {
    @Test
    fun keepsConfiguredHeadersForCanonicalSameOriginAndOmitsUserInfoFromRequests() {
        val history = mutableListOf<Request>()
        val result = fetch("https://test%2Bname:test%3Apass@Example.Invalid/path", history) {
            when (history.size) {
                1 -> redirect(it, "/relative")
                2 -> redirect(it, "https://EXAMPLE.INVALID:443/final")
                else -> success(it)
            }
        }

        assertEquals("synthetic-body", result.content)
        assertEquals("one;two", result.headers.getValue("subscription-userinfo"))
        assertEquals(listOf("/path", "/relative", "/final"), history.map { it.url.encodedPath })
        history.forEach {
            assertEquals(Credentials.basic("test+name", "test:pass"), it.header("Authorization"))
            assertEquals("custom-agent", it.header("User-Agent"))
            assertEquals("synthetic-marker", it.header("X-Custom"))
            assertEquals("", it.url.username)
            assertEquals("", it.url.password)
            assertNull(it.header("Proxy-Authorization"))
        }
    }

    @Test
    fun dropsAllConfiguredHeadersOnHostChangeAndNeverRestoresThem() {
        val history = mutableListOf<Request>()
        fetch("https://fixture:placeholder@example.invalid/initial", history) {
            when (history.size) {
                1 -> redirect(it, "//elsewhere.invalid/next")
                2 -> redirect(it, "https://example.invalid/returns")
                else -> success(it)
            }
        }

        assertEquals(listOf("example.invalid", "elsewhere.invalid", "example.invalid"), history.map { it.url.host })
        assertEquals("synthetic-marker", history.first().header("X-Custom"))
        history.drop(1).forEach {
            assertNull(it.header("Authorization"))
            assertNull(it.header("Cookie"))
            assertNull(it.header("X-Custom"))
            assertNull(it.header("Host"))
            assertNull(it.header("Proxy-Authorization"))
            assertEquals("app-default", it.header("User-Agent"))
        }
    }

    @Test
    fun treatsOriginSchemeAndEffectivePortAsDistinct() {
        listOf(
            "https://example.invalid/first" to "https://example.invalid:8443/next",
            "http://example.invalid/first" to "https://example.invalid/next",
        ).forEach { (first, next) ->
            val history = mutableListOf<Request>()
            fetch(first, history) {
                if (history.size == 1) redirect(it, next) else success(it)
            }
            assertEquals("synthetic-marker", history.single { it.url.encodedPath == "/first" }.header("X-Custom"))
            assertNull(history.last().header("X-Custom"))
            assertEquals("app-default", history.last().header("User-Agent"))
        }
    }

    @Test
    fun upgradeDoesNotPermitASecondHopToDowngrade() {
        val history = mutableListOf<Request>()
        assertThrows(IOException::class.java) {
            fetch("http://example.invalid/initial", history) {
                redirect(it, if (history.size == 1) "https://example.invalid/secure" else "http://example.invalid/back")
            }
        }
        assertEquals(listOf("http", "https"), history.map { it.url.scheme })
    }

    @Test
    fun disallowsRedirectWithUserInfoUnsupportedSchemeOrDowngradeBeforeSending() {
        for (next in listOf(
            "https://new:placeholder@example.invalid/next",
            "https://:placeholder@elsewhere.invalid/next",
            "ftp://example.invalid/next",
            "file:///synthetic",
            "http://example.invalid/next",
            "http://elsewhere.invalid/next",
        )) {
            val history = mutableListOf<Request>()
            assertThrows(IOException::class.java) {
                fetch("https://example.invalid/initial", history) { redirect(it, next) }
            }
            assertEquals(1, history.size)
        }
    }

    @Test
    fun rejectsNonHttpInitialUrlAndCapsRedirectRequests() {
        val history = mutableListOf<Request>()
        assertThrows(IOException::class.java) {
            fetch("file:///synthetic", history) { error("must not execute") }
        }
        assertTrue(history.isEmpty())
        assertThrows(IOException::class.java) {
            fetch("https://example.invalid/initial", history) { redirect(it, "/other") }
        }
        assertEquals(3, history.size)
    }

    @Test
    fun retainsApprovedPlainHttpAndLimitsDedicatedProxyAuthToTheProxy() {
        val history = mutableListOf<Request>()
        fetch("http://example.invalid/initial", history, proxyAuth = "synthetic-proxy") {
            when (history.size) {
                1 -> redirect(it, "/legacy")
                2 -> redirect(it, "https://example.invalid/upgrade")
                else -> success(it)
            }
        }
        assertEquals(listOf("synthetic-proxy", "synthetic-proxy", null), history.map { it.header("Proxy-Authorization") })
        assertEquals(listOf("synthetic-marker", "synthetic-marker", null), history.map { it.header("X-Custom") })
        assertTrue(SubscriptionHttpRedirects.permitsProxyAuthentication(history[0]))
        assertFalse(SubscriptionHttpRedirects.permitsProxyAuthentication(history[2]))
        assertTrue(
            SubscriptionHttpRedirects.permitsProxyAuthentication(
                history[2].newBuilder().method("CONNECT", null).build()
            )
        )
    }

    @Test
    fun appDownloaderAuthenticatesOnlyTheLoopbackConnectRequest() {
        val fixture = Executors.newSingleThreadExecutor()
        try {
            ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { listener ->
                listener.soTimeout = 4000
                val lines = fixture.submit<List<String>> {
                    listener.accept().use { socket ->
                        socket.soTimeout = 4000
                        val input = socket.getInputStream().bufferedReader(Charsets.US_ASCII)
                        val head = generateSequence { input.readLine()?.takeUnless(String::isEmpty) }.toList()
                        socket.getOutputStream().write(
                            "HTTP/1.1 502 Fixture does not establish a tunnel\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                                .toByteArray(Charsets.US_ASCII)
                        )
                        head
                    }
                }
                // The explicitly local test proxy reads only its own CONNECT request
                // and rejects it; it never resolves or connects to the reserved host.
                assertThrows(IOException::class.java) {
                    HttpUtil.getUrlContentResponseWithUserAgent(
                        UrlContentRequest(
                            url = "https://fixture:placeholder@example.invalid/subscription",
                            timeout = 4000,
                            httpPort = listener.localPort,
                            proxyUsername = "test-proxy",
                            proxyPassword = "placeholder",
                        )
                    )
                }
                val head = lines.get(5, TimeUnit.SECONDS)
                assertEquals("CONNECT example.invalid:443 HTTP/1.1", head.first())
                assertEquals(
                    Credentials.basic("test-proxy", "placeholder"),
                    head.single { it.startsWith("Proxy-Authorization:", ignoreCase = true) }.substringAfter(": ").trim(),
                )
                assertFalse(head.any { it.startsWith("Authorization:", ignoreCase = true) })
            }
        } finally {
            fixture.shutdownNow()
        }
    }

    private fun fetch(
        url: String,
        history: MutableList<Request>,
        proxyAuth: String? = "synthetic-loopback",
        execute: (Request) -> Response,
    ): HttpUtil.UrlContentResponse = SubscriptionHttpRedirects.fetch(
        url,
        "app-default",
        "custom-agent",
        mapOf(
            "X-Custom" to "synthetic-marker",
            "Cookie" to "synthetic-cookie",
            "Host" to "example.invalid",
            "pROXY-authorizatioN" to "synthetic-wrong-proxy",
        ),
        proxyAuth,
    ) {
        history += it
        execute(it)
    }

    private fun redirect(request: Request, location: String): Response =
        Response.Builder().request(request).protocol(Protocol.HTTP_1_1).code(302)
            .message("Found").header("Location", location).body("".toResponseBody()).build()

    private fun success(request: Request): Response =
        Response.Builder().request(request).protocol(Protocol.HTTP_1_1).code(200)
            .message("OK").addHeader("subscription-userinfo", "one").addHeader("subscription-userinfo", "two")
            .body("synthetic-body".toResponseBody()).build()
}
