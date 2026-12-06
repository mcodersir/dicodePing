package com.v2ray.ang.core

import com.google.gson.JsonParser
import kotlinx.coroutines.suspendCancellableCoroutine
import okhttp3.Call
import okhttp3.Callback
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Proxy
import java.util.concurrent.TimeUnit
import kotlin.coroutines.resume

/** One request to the configured existing URL through a proved unauthenticated IPv4 loopback inbound. */
internal object ActiveRouteDiagnostic514 {
    fun eligiblePort(content: String): Int? = runCatching {
        if (content.length > 1_048_576) return null
        val inbounds = JsonParser.parseString(content).asJsonObject.getAsJsonArray("inbounds")
        val inbound = inbounds.mapNotNull { it.asJsonObject.takeIf { row -> row.get("tag")?.asString == "socks" } }
            .singleOrNull() ?: return null
        val port = inbound.get("port")?.asInt?.takeIf { it in 1..65535 } ?: return null
        val matchingPorts = inbounds.count { it.asJsonObject.get("port")?.asInt == port }
        port.takeIf {
            matchingPorts == 1 && inbound.get("protocol")?.asString in setOf("socks", "mixed") &&
                inbound.get("listen")?.asString == "127.0.0.1" &&
                inbound.getAsJsonObject("settings")?.get("auth")?.asString == "noauth"
        }
    }.getOrNull()

    suspend fun measure(port: Int, url: String): Long = suspendCancellableCoroutine { continuation ->
        val request = runCatching { Request.Builder().url(url).header("Cache-Control", "no-store").build() }
            .getOrNull()?.takeIf { it.url.username.isEmpty() && it.url.password.isEmpty() }
        if (request == null || port !in 1..65535) {
            continuation.resume(-1L)
            return@suspendCancellableCoroutine
        }
        val budget = ModuleCatalogData514.HealthTimeoutSeconds.toLong()
        val client = OkHttpClient.Builder()
            .proxy(Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", port)))
            .followRedirects(false).followSslRedirects(false).retryOnConnectionFailure(false)
            .connectTimeout(budget, TimeUnit.SECONDS).callTimeout(budget, TimeUnit.SECONDS)
            .build()
        val call = client.newCall(request)
        continuation.invokeOnCancellation { call.cancel() }
        val started = System.nanoTime()
        fun finish(value: Long) {
            client.connectionPool.evictAll()
            if (continuation.isActive) continuation.resume(value)
        }
        call.enqueue(object : Callback {
            override fun onFailure(call: Call, e: IOException) = finish(-1L)
            override fun onResponse(call: Call, response: Response) {
                val value = runCatching {
                    response.use {
                        val body = it.peekBody(65537).string()
                        if (ProxyHealthResponse.accepts(request.url.toString(), it.code, body)) {
                            TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started).coerceAtLeast(1L)
                        } else -1L
                    }
                }.getOrDefault(-1L)
                finish(value)
            }
        })
    }
}
