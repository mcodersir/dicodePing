package com.v2ray.ang.util

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class ConnectionDiagnosticRecordTest {
    @Test
    fun onlyDocumentedFoxRoutesAreRecognized() {
        assertEquals(DiagnosticEntryRoute.FOX_DIRECT, DiagnosticEntryRoute.fromFoxState(true, "fox-direct"))
        assertEquals(DiagnosticEntryRoute.FOX_VIA_WARP, DiagnosticEntryRoute.fromFoxState(true, "fox-via-warp"))
        assertEquals(DiagnosticEntryRoute.FOX_ENTRY_UNKNOWN, DiagnosticEntryRoute.fromFoxState(true, null))
        assertEquals(DiagnosticEntryRoute.FOX_ENTRY_UNKNOWN, DiagnosticEntryRoute.fromFoxState(true, "secret@example.invalid"))
        assertEquals(DiagnosticEntryRoute.NON_FOX, DiagnosticEntryRoute.fromFoxState(false, "fox-via-warp"))
    }

    @Test
    fun reportRejectsPayloadsAndRetainsOnlyTheNewestStructuredRecords() {
        val first = ConnectionDiagnosticRecord.format(1, ConnectionDiagnosticEvent.READY, DiagnosticEntryRoute.FOX_DIRECT)
        val second = ConnectionDiagnosticRecord.format(2, ConnectionDiagnosticEvent.MANUAL_DELAY_FAILED, DiagnosticEntryRoute.FOX_DIRECT, 1_234)
        val third = ConnectionDiagnosticRecord.format(3, ConnectionDiagnosticEvent.STOPPING, DiagnosticEntryRoute.FOX_DIRECT)
        val source = sequenceOf(
            first, second, "$second https://secret.example.invalid/ip",
            third, "72.1.1.1 authentication=secret", "elapsed_since_boot_ms=12 event=READY entry="
        )
        assertEquals(listOf(second, third), ConnectionDiagnosticRecord.retainedRecords(source, 2))
    }

    @Test
    fun readinessIsDistinctFromManualHealthAndOnlyMonotonicNumbersAreEmitted() {
        assertEquals(
            "elapsed_since_boot_ms=0 event=READY entry=FOX_ENTRY_UNKNOWN",
            ConnectionDiagnosticRecord.format(-4, ConnectionDiagnosticEvent.READY, DiagnosticEntryRoute.FOX_ENTRY_UNKNOWN),
        )
        assertEquals(
            "elapsed_since_boot_ms=42 event=MANUAL_DELAY_SUCCEEDED entry=FOX_VIA_WARP duration_ms=600000",
            ConnectionDiagnosticRecord.format(42, ConnectionDiagnosticEvent.MANUAL_DELAY_SUCCEEDED, DiagnosticEntryRoute.FOX_VIA_WARP, Long.MAX_VALUE),
        )
    }
}
