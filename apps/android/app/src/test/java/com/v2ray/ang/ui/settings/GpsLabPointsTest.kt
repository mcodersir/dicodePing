package com.v2ray.ang.ui.settings

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class GpsLabPointsTest {
    @Test
    fun offlineMapNorthSouthEdgesAndLongitudeStayUnmirrored() {
        assertEquals(MockGpsPoint.parse("90", "-180"), GpsLabProjection.point(0.0, 0.0))
        assertEquals(MockGpsPoint.parse("-90", "180"), GpsLabProjection.point(1.0, 1.0))
        assertEquals(MockGpsPoint.parse("۰", "۹۰"), GpsLabProjection.point(0.75, 0.5))
        assertEquals(GpsLabProjection.Fraction(0.75, 0.5),
            GpsLabProjection.project(MockGpsPoint.parse("۰", "۹۰")!!))
        for (invalid in listOf(Double.NaN, Double.POSITIVE_INFINITY, -0.01, 1.00001))
            assertNull(GpsLabProjection.point(invalid, 0.5))
    }

    @Test
    fun recentsAndFavoritesAreBoundedCanonicalIndependentAndDeletable() {
        val lab = GpsLabPoints()
        (0..10).forEach {
            val p = MockGpsPoint.parse(it.toString(), "-0.000001")!!
            lab.toggleFavorite(p)
            lab.recordSuccessfulTest(p)
        }
        assertEquals(GpsLabPoints.Limit, lab.favorites.size)
        assertEquals(GpsLabPoints.Limit, lab.recent.size)
        val same = MockGpsPoint.parse("۱۰", "۰")!!
        assertTrue(lab.isFavorite(same))
        lab.toggleFavorite(same)
        assertFalse(lab.isFavorite(same))
        lab.recordSuccessfulTest(same)
        val stored = lab.serialize()
        val reopened = GpsLabPoints.parse(stored)
        assertEquals(stored, reopened.serialize())
        assertEquals(same, reopened.recent.first())
        reopened.clearHistory()
        assertTrue(reopened.recent.isEmpty())
        assertEquals(7, reopened.favorites.size)
    }

    @Test
    fun malformedOrBeyondLimitStorageCannotProduceCoordinates() {
        for (input in listOf("F NaN 0.00000\n", "R 1.00000 2.00000\n", "F 90.00001 0.00000\n",
            "F 1.00000 2.00000\nF 1.00000 2.00000\n", "F 1.00000 2.00000\n" + "x".repeat(1024))) {
            val loaded = GpsLabPoints.parse(input)
            assertTrue(loaded.favorites.isEmpty())
            assertTrue(loaded.recent.isEmpty())
        }
    }
}
