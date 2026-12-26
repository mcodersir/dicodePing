package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class FoxHelperLogTest {
    @Test fun upstreamUdpSuccessIsInformational() {
        assertEquals(FoxHelperLog.Level.INFO, FoxHelperLog.level(
            "2026-12-25T15:28:50Z INFO  upstream UDP connection established proxy=example.test:2499"))
    }

    @Test fun preservesRealWarningsErrorsAndDebug() {
        assertEquals(FoxHelperLog.Level.WARN, FoxHelperLog.level("2026-12-25T15:28:50+03:30 WARN  retry"))
        assertEquals(FoxHelperLog.Level.ERROR, FoxHelperLog.level("2026-12-25T15:28:50.123Z ERROR connection failed"))
        assertEquals(FoxHelperLog.Level.DEBUG, FoxHelperLog.level("2026-12-25T15:28:50Z DEBUG probe"))
    }

    @Test fun onlyTrustedPrefixSetsSeverity() {
        assertEquals(FoxHelperLog.Level.WARN, FoxHelperLog.level("panic: INFO not a structured log"))
        assertEquals(FoxHelperLog.Level.ERROR, FoxHelperLog.level("2026-12-25T15:28:50Z ERROR embedded INFO"))
        assertEquals(FoxHelperLog.Level.WARN, FoxHelperLog.level(""))
    }
}
