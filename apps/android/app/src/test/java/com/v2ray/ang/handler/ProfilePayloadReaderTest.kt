package com.v2ray.ang.handler

import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class ProfilePayloadReaderTest {
    @Test fun unchangedExactPayloadReusesParseAndChangedPayloadCannotCollideByStringHash() {
        var parses = 0
        val parse: (String) -> ProfileItem? = { raw ->
            parses++
            ProfileItem.create(EConfigType.VLESS).apply { remarks = raw }
        }
        val first = requireNotNull(ProfilePayloadReader.read("Aa", null, parse))
        repeat(1_000) { assertSame(first, ProfilePayloadReader.read("Aa", first, parse)) }
        assertEquals(1, parses)
        assertEquals("Aa".hashCode(), "BB".hashCode())
        val changed = requireNotNull(ProfilePayloadReader.read("BB", first, parse))
        assertNotEquals(first.revision, changed.revision)
        assertEquals("BB", changed.profile.remarks)
        assertEquals(2, parses)
        assertNull(ProfilePayloadReader.read(null, changed, parse))
        assertNull(ProfilePayloadReader.read("", changed, parse))
    }
}
