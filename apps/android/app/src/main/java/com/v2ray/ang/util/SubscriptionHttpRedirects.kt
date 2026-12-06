package com.v2ray.ang.util

import okhttp3.Credentials
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.Request
import okhttp3.Response
import java.io.IOException

/** Applies credentials only to the initial subscription origin, never to a different redirect origin. */
internal object SubscriptionHttpRedirects {
    @Throws(IOException::class)
    fun fetch(
        url: String?,
        defaultUserAgent: String,
        userAgent: String?,
        customHeaders: Map<String, String>,
        loopbackProxyAuthorization: String?,
        execute: (Request) -> Response
    ): HttpUtil.UrlContentResponse {
        val original = url?.toHttpUrlOrNull() ?: throw IOException("Invalid subscription URL")
        val authorization = if (original.hasCredentials()) {
            Credentials.basic(original.username, original.password)
        } else null
        var current = original.newBuilder().username("").password("").build()
        var useConfiguredHeaders = true

        // Preserve the existing limit of three total requests.
        repeat(3) {
            val builder = Request.Builder()
                .url(current)
                .get()
                .header("User-Agent", userAgent?.takeIf { useConfiguredHeaders && it.isNotBlank() } ?: defaultUserAgent)
                .header("Connection", "close")
            if (useConfiguredHeaders) {
                authorization?.let { builder.header("Authorization", it) }
                for ((name, value) in customHeaders) {
                    if (name.equals("Proxy-Authorization", ignoreCase = true)) continue
                    try {
                        builder.header(name, value)
                    } catch (_: IllegalArgumentException) {
                        // Ignore a malformed saved header without printing it.
                    }
                }
            }
            // Plain HTTP over the explicitly configured loopback proxy still
            // gets its legacy preemptive auth. HTTPS does not put proxy
            // credentials in the tunneled origin request; only CONNECT gets them.
            if (!current.isHttps && loopbackProxyAuthorization != null) {
                builder.header("Proxy-Authorization", loopbackProxyAuthorization)
            }

            execute(builder.build()).use { response ->
                when {
                    response.isRedirect -> {
                        val location = response.header("Location")?.takeIf { it.isNotBlank() }
                            ?: throw IOException("Redirect location not found")
                        val next = current.resolve(location)
                            ?: throw IOException("Invalid subscription redirect")
                        if (next.hasCredentials() || (current.isHttps && !next.isHttps)) {
                            throw IOException("Disallowed subscription redirect")
                        }
                        useConfiguredHeaders = useConfiguredHeaders && current.sameOrigin(next)
                        current = next
                    }
                    response.isSuccessful -> return HttpUtil.UrlContentResponse(
                        response.body.string(),
                        response.headers.toMultimap().mapValues { it.value.joinToString(";") }
                    )
                    else -> throw IOException("Request failed with status code ${response.code}")
                }
            }
        }
        throw IOException("Too many redirects")
    }

    internal fun permitsProxyAuthentication(request: Request): Boolean =
        !request.url.isHttps || request.method == "CONNECT"

    private fun HttpUrl.hasCredentials(): Boolean = username.isNotEmpty() || password.isNotEmpty()

    private fun HttpUrl.sameOrigin(other: HttpUrl): Boolean =
        scheme == other.scheme && host == other.host && port == other.port
}
