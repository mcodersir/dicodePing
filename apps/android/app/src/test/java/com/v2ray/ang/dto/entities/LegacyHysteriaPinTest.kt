package com.v2ray.ang.dto.entities

import com.google.gson.Gson
import com.google.gson.JsonParser
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class LegacyHysteriaPinTest {
    private val gson = Gson()

    @Test fun oldSerializedKeyMigratesAndIsRemovedOnSave() {
        val profile = gson.fromJson("""{"configType":"HYSTERIA2","pinSHA256":"legacy-fixture"}""", ProfileItem::class.java)
        assertTrue(profile.migrateLegacyHysteriaPin())
        assertFalse(profile.migrateLegacyHysteriaPin())
        assertEquals("legacy-fixture", profile.pinnedCA256)
        assertFalse(JsonParser.parseString(gson.toJson(profile)).asJsonObject.has("pinSHA256"))
    }

    @Test fun preservesExistingPinAndNeverMigratesAnotherProtocol() {
        val existing = gson.fromJson("""{"configType":"HYSTERIA2","pinnedCA256":"current-fixture","pinSHA256":"legacy-fixture"}""", ProfileItem::class.java)
        assertFalse(existing.migrateLegacyHysteriaPin())
        assertEquals("current-fixture", existing.pinnedCA256)
        val unrelated = gson.fromJson("""{"configType":"VLESS","pinSHA256":"legacy-fixture"}""", ProfileItem::class.java)
        assertFalse(unrelated.migrateLegacyHysteriaPin())
    }
}
