package com.v2ray.ang.ui.settings

import com.v2ray.ang.core.AndroidModuleCatalogPolicy514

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

internal enum class MockGpsDuration(val minutes: Int) {
    OneMinute(1), FiveMinutes(5), FifteenMinutes(15);

    val millis: Long get() = minutes * 60_000L

    companion object {
        val default = FiveMinutes
    }
}

/** The owner must tick this foreground-only session and close it on lifecycle stop. */
internal class MockGpsSession(
    private val backend: MockGpsBackend,
    private val elapsedMillis: () -> Long,
) {
    enum class Result { Started, Stopped, Expired, SelectApp, Unavailable, CleanupRequired }

    private var installed = false
    private var currentPoint: MockGpsPoint? = null
    private var deadlineMillis: Long? = null

    fun remainingMillis(): Long = deadlineMillis?.let { (it - elapsedMillis()).coerceAtLeast(0L) } ?: 0L

    fun remainingSeconds(): Long = (remainingMillis() + 999L) / 1_000L

    /**
     * Only the user's foreground Start button calls this entry point. The catalog cannot grant
     * the developer setting: the LocationManager still enforces it at provider installation.
     * Cleanup remains independently callable even if eligibility changes.
     */
    fun startExplicitly(
        point: MockGpsPoint,
        duration: MockGpsDuration,
        isForeground: Boolean,
        catalog: AndroidModuleCatalogPolicy514 = AndroidModuleCatalogPolicy514.current,
    ): Result {
        if (!isForeground || !catalog.supportsDeveloperLocationFixture()) return Result.Unavailable
        return start(point, duration)
    }

    private fun start(point: MockGpsPoint, duration: MockGpsDuration): Result {
        if (installed) return Result.CleanupRequired
        return try {
            backend.install()
            installed = true
            currentPoint = point
            deadlineMillis = elapsedMillis() + duration.millis
            refresh()
        } catch (_: SecurityException) {
            Result.SelectApp
        } catch (_: RuntimeException) {
            Result.Unavailable
        }
    }

    fun refresh(): Result {
        val point = currentPoint ?: return Result.Stopped
        if (remainingMillis() == 0L) {
            val cleanup = stop()
            return if (cleanup == Result.Stopped) Result.Expired else cleanup
        }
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
        deadlineMillis = null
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
