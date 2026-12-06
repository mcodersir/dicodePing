package com.v2ray.ang.util

import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class DiagnosticXDriveRedactionTest {
    @Test fun removesMultilineXDriveObjectAndStandaloneSecretArrays() {
        val sample = """
            before {"xdriveSettings":{
              "remoteFolder":"fixture-folder",
              "secrets":["fixture-client","fixture-secret","fixture-refresh"],
              "template":{"headers":{"X-Key":"fixture-template-token"}, "nested":[{"marker":"braces } ] and escaped \" quotes"}]}
            },"after":"visible"}
            {"SeCrEtS":["fixture-array [ ] } \" marker", "fixture-array-two"], "next":"retained"}
        """.trimIndent()
        val safe = DiagnosticSensitiveFields.redact(sample)
        for (marker in listOf("fixture-folder", "fixture-client", "fixture-secret", "fixture-refresh",
            "fixture-template-token", "fixture-array", "fixture-array-two")) assertFalse(safe.contains(marker))
        assertTrue(safe.contains("before"))
        assertTrue(safe.contains("\"after\":\"visible\""))
        assertTrue(safe.contains("\"next\":\"retained\""))
    }

    @Test fun removesCredentialsFromEmbeddedJsonStrings() {
        for (sample in listOf(
            """before "{\"secrets\":[\"fixture-escaped\"],\"next\":\"retained\"}" after""",
            """before "{\u0022secrets\u0022:[\u0022fixture-escaped\u0022],\u0022next\u0022:\u0022retained\u0022}" after""",
        )) {
            val safe = DiagnosticSensitiveFields.redact(sample)
            assertFalse(safe.contains("fixture-escaped"))
            assertTrue(safe.contains("[redacted]"))
            assertTrue(safe.contains("retained"))
            assertTrue(safe.endsWith(" after"))
        }
    }

    @Test fun truncatedOrMalformedContainersFailClosed() {
        for (sample in listOf(
            """before {"secrets":["fixture-truncated""",
            """before {"xdriveSettings":{"template":[{"key":"fixture-truncated"}]""",
            """before {"secrets":["fixture-truncated"}] message fragment""",
        )) {
            val safe = DiagnosticSensitiveFields.redact(sample)
            assertTrue(safe.startsWith("before"))
            assertFalse(safe.contains("fixture-truncated"))
            assertTrue(safe.endsWith("\"[redacted]\""))
        }
    }
}
