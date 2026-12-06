package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class XDriveTransportTest {
    @Test fun acceptsSupportedSettingsAndPreservesProviderAndExtensionFields() {
        val raw = """{"service":"google-drive","secrets":["fixture-id","fixture-secret","fixture-refresh"],"segmentBytes":8192,"future":{"a":1}}"""
        val settings = requireNotNull(XDriveTransport.parseSettings(raw))
        assertEquals(8192, settings.get("segmentBytes").asInt)
        assertEquals("fixture-refresh", settings.getAsJsonArray("secrets")[2].asString)
        assertEquals(1, settings.getAsJsonObject("future").get("a").asInt)
        assertNotNull(XDriveTransport.parseSettings("""{"service":"local"}"""))
        assertNotNull(XDriveTransport.parseSettings("""{"service":"template","template":{"example":true}}"""))
        assertNotNull(XDriveTransport.parseSettings("""{"service":"s3","s3":{"endpoint":"https://example.invalid","bucket":"fixture"},"secrets":["fixture-access","fixture-secret"]}"""))
    }

    @Test fun refusesMalformedConfigAndWrongCredentialTypesWithoutReturningValues() {
        listOf(
            "", "{", "[]", """{"service":"other"}""",
            """{"service":"google-drive","secrets":["fixture-id",null,"fixture-refresh"]}""",
            """{"service":"google-drive","secrets":["fixture-id","fixture-secret",""]}""",
            """{"service":"local","segmentBytes":4294967296}""",
            """{"service":"local","segmentBytes":"2"}""",
            """{"service":"local","flushIntervalMs":-1}""",
            """{"service":"s3"}""",
            """{"service":"template","template":"string"}""",
        ).forEach { assertNull(XDriveTransport.parseSettings(it)) }
    }

    @Test fun requiresThePinnedCoreVlessEncryptionShape() {
        val fixture = java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(ByteArray(32))
        assertTrue(XDriveTransport.supportsVlessEncryption("mlkem768x25519plus.native.0rtt.$fixture"))
        assertFalse(XDriveTransport.supportsVlessEncryption("none"))
        assertFalse(XDriveTransport.supportsVlessEncryption("mlkem768x25519plus.native.0rtt.short"))
        assertFalse(XDriveTransport.supportsVlessEncryption("mlkem768x25519plus.native.invalid.$fixture"))
    }

    @Test fun recognizesNestedTypedAndCustomPayloadsWithoutFalseMatchesInText() {
        assertTrue(XDriveTransport.containsPrivateTransport("""{"outbounds":[{"streamSettings":{"network":"xdrive"}}]}"""))
        assertTrue(XDriveTransport.containsPrivateTransport("""{"outbounds":[{"streamSettings":{"method":"xdrive"}}]}"""))
        assertTrue(XDriveTransport.containsPrivateTransport("""{"streamSettings":{"\u0078driveSettings":{}}}"""))
        assertTrue(XDriveTransport.containsPrivateTransport("""{"streamSettings":{"xdriveSettings":{"secrets":["fixture"]}"""))
        assertFalse(XDriveTransport.containsPrivateTransport("""{"remarks":"mentions xdrive or xdriveSettings","outbounds":[{"streamSettings":{"network":"tcp"}}]}"""))
    }
}
