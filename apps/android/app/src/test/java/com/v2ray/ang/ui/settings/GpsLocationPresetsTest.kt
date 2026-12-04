package com.v2ray.ang.ui.settings

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class GpsLocationPresetsTest {
    @Test fun citiesFindableInBothLanguagesAndWithAliases() {
        val abbas = GpsLocationPresets.search("بندر عباس").single()
        assertEquals(abbas, GpsLocationPresets.search("bANDAR abBas").single())
        assertEquals("بندرعباس", abbas.label(true))
        assertEquals("Bandar Abbas", abbas.label(false))
        assertEquals("Istanbul", GpsLocationPresets.search("Turkiye").single().en)
        assertEquals("Toronto", GpsLocationPresets.search("كانادا").single().en)
        assertTrue(GpsLocationPresets.search("not a real city").isEmpty())
    }

    @Test fun coordinatesWorkWithExistingMockLocationParserAndContainBothHemispheres() {
        val all = GpsLocationPresets.search("")
        assertEquals("Tehran", all.first().en)
        assertEquals(all.size, all.map { it.en }.distinct().size)
        all.forEach { assertNotNull(MockGpsPoint.parse(it.latitude, it.longitude), it.en) }
        assertEquals(-33.8688, all.single { it.en == "Sydney" }.latitude.toDouble(), 0.00001)
        assertEquals(-74.006, all.single { it.en == "New York" }.longitude.toDouble(), 0.00001)
    }
}
