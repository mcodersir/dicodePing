package com.v2ray.ang.handler

import okhttp3.Interceptor
import okhttp3.Request
import okhttp3.Response

/** Keeps WebDAV credentials and request bodies on the configured origin. */
internal object WebDavRedirects : Interceptor {
    private const val MAX_REDIRECTS = 5
    private val redirectCodes = setOf(301, 302, 303, 307, 308)

    override fun intercept(chain: Interceptor.Chain): Response {
        val original = chain.request()
        var request = original
        var redirects = 0
        while (true) {
            val response = chain.proceed(request)
            if (redirects == MAX_REDIRECTS) return response
            val next = nextRequest(original, request, response.code, response.header("Location"))
                ?: return response
            // Application interceptors can retry sequentially once the previous body is closed.
            response.close()
            request = next
            redirects++
        }
    }

    internal fun nextRequest(original: Request, current: Request, code: Int, location: String?): Request? {
        if (code !in redirectCodes || location.isNullOrBlank()) return null
        // Never reinterpret a backup write or a directory creation as a successful GET.
        if (current.method != "GET" && (code !in 307..308 || current.body?.isOneShot() == true ||
                current.body?.isDuplex() == true)
        ) return null

        val target = current.url.resolve(location) ?: return null
        val origin = original.url
        if (target.scheme != origin.scheme || target.host != origin.host || target.port != origin.port ||
            target.encodedUsername.isNotEmpty() || target.encodedPassword.isNotEmpty()
        ) return null

        return current.newBuilder().url(target).build()
    }
}
