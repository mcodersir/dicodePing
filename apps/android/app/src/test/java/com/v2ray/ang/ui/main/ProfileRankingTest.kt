package com.v2ray.ang.ui.main

import com.google.gson.Gson
import com.v2ray.ang.dto.entities.ServerAffiliationInfo
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertSame
import org.junit.jupiter.api.Test

class ProfileRankingTest {
    private data class TestRow(val id: String, val latency: Long, val speed: Double?)
    private val rows = listOf(
        TestRow("failed", -1, null),
        TestRow("first", 30, 2.0),
        TestRow("nan", 0, Double.NaN),
        TestRow("fast", 10L, 12.0),
        TestRow("tie", 30, 2.0),
        TestRow("zero", 0, 0.0),
    )

    private fun rank(ranking: ProfileRanking) = rankProfiles(rows, ranking, TestRow::latency, TestRow::speed)

    @Test fun noRankPreservesSourceAndManualOrder() {
        assertSame(rows, rank(ProfileRanking.Default))
    }

    @Test fun positiveLatencyFirstUnknownLastAndTiesStable() {
        assertEquals(listOf("fast", "first", "tie", "failed", "nan", "zero"), rank(ProfileRanking.LowestLatency).map(TestRow::id))
    }

    @Test fun numericSpeedSortsDescendingAndKeepsMissingResultsAtTheEnd() {
        assertEquals(listOf("fast", "first", "tie", "zero", "failed", "nan"), rank(ProfileRanking.HighestSpeed).map(TestRow::id))
        assertNull(Double.POSITIVE_INFINITY.validDownloadSpeed())
        assertNull((-1.0).validDownloadSpeed())
    }

    @Test fun quotaOnlyExistsForPositiveReportedTotalAndDoesNotOverflow() {
        assertNull(profileQuota(0, 1, 2))
        assertNull(profileQuota(-1, 1, 2))
        assertEquals(ProfileQuota(1.0, 2.0, 1f / 3), profileQuota(3_000_000_000, -1, 1_000_000_000))
        assertEquals(1f, requireNotNull(profileQuota(Long.MAX_VALUE, Long.MAX_VALUE, Long.MAX_VALUE)).fraction, 0f)
        assertEquals(0.0, requireNotNull(profileQuota(100, 100, 100)).remainingGigabytes, 0.0)
    }

    @Test fun existingStoredSpeedTextStillLoadsWithoutPretendingThereIsANumericMeasurement() {
        val gson = Gson()
        val legacy = gson.fromJson("""{"speedText":"12 Mbps"}""", ServerAffiliationInfo::class.java)
        assertEquals("12 Mbps", legacy.speedText)
        assertNull(legacy.downloadMbps)
        val newValue = legacy.copy(downloadMbps = 12.0)
        assertEquals(newValue, gson.fromJson(gson.toJson(newValue), ServerAffiliationInfo::class.java))
    }
}
