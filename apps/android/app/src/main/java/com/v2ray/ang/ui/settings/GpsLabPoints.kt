package com.v2ray.ang.ui.settings

import java.util.Locale

/** Coordinates originate only from explicit test-map, preset, or manual selection. */
internal object GpsLabProjection {
    internal data class Fraction(val x: Double, val y: Double)

    fun point(x: Double, y: Double): MockGpsPoint? {
        if (x !in 0.0..1.0 || y !in 0.0..1.0) return null
        return MockGpsPoint.parse(input(90.0 - 180.0 * y), input(360.0 * x - 180.0))
    }

    fun project(point: MockGpsPoint): Fraction =
        Fraction((point.longitude + 180.0) / 360.0, (90.0 - point.latitude) / 180.0)

    fun input(value: Double): String = String.format(Locale.ROOT, "%.5f", value)
        .let { if (it == "-0.00000") "0.00000" else it }
}

/** No real-location inputs or timestamps; fixed-size, explicit synthetic point lists only. */
internal class GpsLabPoints {
    private val saved = mutableListOf<MockGpsPoint>()
    private val used = mutableListOf<MockGpsPoint>()
    val favorites: List<MockGpsPoint> get() = saved.toList()
    val recent: List<MockGpsPoint> get() = used.toList()

    fun isFavorite(point: MockGpsPoint) = saved.any { same(it, point) }

    fun toggleFavorite(point: MockGpsPoint) {
        if (!saved.removeAll { same(it, point) }) put(saved, point)
    }

    fun recordSuccessfulTest(point: MockGpsPoint) = put(used, point)
    fun clearHistory() = used.clear()

    fun serialize(): String = buildString {
        for ((kind, list) in listOf("F" to saved, "H" to used)) list.forEach {
            append(kind).append(' ').append(GpsLabProjection.input(it.latitude))
                .append(' ').append(GpsLabProjection.input(it.longitude)).append('\n')
        }
    }

    private fun put(list: MutableList<MockGpsPoint>, point: MockGpsPoint) {
        list.removeAll { same(it, point) }
        list.add(0, point)
        if (list.size > Limit) list.removeAt(list.lastIndex)
    }

    companion object {
        const val Limit = 8
        const val MaxBytes = 1024
        fun parse(source: String): GpsLabPoints {
            val empty = GpsLabPoints()
            if (source.length > MaxBytes || source.any { it != '\n' && it !in ' '..'~' }) return empty
            val result = GpsLabPoints()
            for (row in source.split('\n').let { if (it.lastOrNull() == "") it.dropLast(1) else it }) {
                val fields = row.split(' ')
                if (fields.size != 3) return empty
                val point = MockGpsPoint.parse(fields[1], fields[2]) ?: return empty
                if (fields[1] != GpsLabProjection.input(point.latitude) ||
                    fields[2] != GpsLabProjection.input(point.longitude)) return empty
                val list = when (fields[0]) {
                    "F" -> result.saved
                    "H" -> result.used
                    else -> return empty
                }
                if (list.size >= Limit || list.any { same(it, point) }) return empty
                list.add(point)
            }
            return result
        }

        private fun same(a: MockGpsPoint, b: MockGpsPoint): Boolean =
            GpsLabProjection.input(a.latitude) == GpsLabProjection.input(b.latitude) &&
                GpsLabProjection.input(a.longitude) == GpsLabProjection.input(b.longitude)
    }
}
