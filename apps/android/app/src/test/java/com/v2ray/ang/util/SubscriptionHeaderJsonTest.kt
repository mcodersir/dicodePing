package com.v2ray.ang.util

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class SubscriptionHeaderJsonTest {
    @Test fun missingBlankAndJsonNullHeadersAreAbsent() {
        for (input in listOf(null, "", "   ", "null", "[]")) {
            assertTrue(JsonUtil.parseHeadersToMap(input).isEmpty())
        }
        assertEquals(mapOf("X-Synthetic" to "value"), JsonUtil.parseHeadersToMap("""{"X-Synthetic":"value","X-Null":null}"""))
    }
}
