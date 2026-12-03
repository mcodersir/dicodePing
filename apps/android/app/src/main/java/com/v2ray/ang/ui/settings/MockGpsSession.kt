package com.v2ray.ang.ui.settings

/** An explicitly user-entered test point. Nothing here reads location or writes it to storage. */
@ConsistentCopyVisibility
internal data class MockGpsPoint private constructor(val latitude: Double, val longitude: Double) {
    companion object {
        fun parse(latitude: String, longitude: String): MockGpsPoint? {
            val lat = parseDecimal(latitude) ?: return null
            val lon = parseDecimal(longitude) ?: return null
            if (lat !in -90.0..90.0 || lon !in -180.0..180.0) return null
            return MockGpsPoint(lat, lon)
        }

        private val decimal = Regex("""[+-]?(?:[0-9]+(?:[.][0-9]*)?|[.][0-9]+)""")

        private fun parseDecimal(input: String): Double? {
            val text = input.trim().map { char ->
                when (char) {
                    '٫' -> '.'
                    '−' -> '-'
                    else -> char.digitToIntOrNull()?.digitToChar() ?: char
                }
            }.joinToString("")
            return text.takeIf(decimal::matches)?.toDoubleOrNull()
        }
    }
}

internal interface MockGpsBackend {
    fun install()
    fun publish(point: MockGpsPoint)
    fun remove()
}

/** The owner must close this short, foreground-only session, including on lifecycle stop. */
internal class MockGpsSession(private val backend: MockGpsBackend) {
    enum class Result { Started, Stopped, SelectApp, Unavailable, CleanupRequired }

    private var installed = false
    private var currentPoint: MockGpsPoint? = null

    fun start(point: MockGpsPoint): Result {
        if (installed) return Result.CleanupRequired
        return try {
            backend.install()
            installed = true
            currentPoint = point
            refresh()
        } catch (_: SecurityException) {
            Result.SelectApp
        } catch (_: RuntimeException) {
            Result.Unavailable
        }
    }

    fun refresh(): Result {
        val point = currentPoint ?: return Result.Stopped
        return try {
            backend.publish(point)
            Result.Started
        } catch (_: SecurityException) {
            val cleanup = stop()
            if (cleanup == Result.CleanupRequired) cleanup else Result.SelectApp
        } catch (_: RuntimeException) {
            val cleanup = stop()
            if (cleanup == Result.CleanupRequired) cleanup else Result.Unavailable
        }
    }

    fun stop(): Result {
        currentPoint = null
        if (!installed) return Result.Stopped
        return try {
            backend.remove()
            installed = false
            Result.Stopped
        } catch (_: RuntimeException) {
            Result.CleanupRequired
        }
    }
}
