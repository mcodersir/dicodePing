package com.v2ray.ang.ui.checkupdate

import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class AndroidUpgradePolicyTest {
    private val url = "https://github.com/mcodersir/dicodePing/releases/download/v5.1.2/DicodePing-5.1.2-"

    @Test
    fun acceptsOnlyCanonicalEditionCorrectAssets() {
        assertTrue(AndroidUpgradePolicy.officialAsset(url + "arm64-v8a.apk", "5.1.2", television = false))
        assertTrue(AndroidUpgradePolicy.officialAsset(url + "tv-universal.apk", "5.1.2", television = true))
        assertFalse(AndroidUpgradePolicy.officialAsset(url + "universal.apk", "5.1.2", television = true))
        assertFalse(AndroidUpgradePolicy.officialAsset(url + "android-optimized-universal.apk", "5.1.2", television = false))
        assertFalse(AndroidUpgradePolicy.officialAsset(url + "universal.apk?anything", "5.1.2", television = false))
        assertFalse(AndroidUpgradePolicy.officialAsset(url.replace("github.com", "github.com.evil.example") + "universal.apk", "5.1.2", television = false))
        assertFalse(AndroidUpgradePolicy.officialAsset(url.replace("github.com", "github.com@evil.example") + "universal.apk", "5.1.2", television = false))
        assertFalse(AndroidUpgradePolicy.officialAsset(url + "universal.apk", "5.1.0", television = false))
    }

    @Test
    fun requiresExactNonEmptySignerSetAndNewerMatchingPackageVersion() {
        val installed = "ir.dicode.ping.fdroid"
        fun compatible(id: String = installed, code: Long = 11L, version: String? = "5.1.2", old: Set<String> = setOf("a"),
                       current: Set<String> = setOf("a")) =
            AndroidUpgradePolicy.compatible(installed, id, 10L, code, "5.1.2", version, old, current)
        assertTrue(compatible())
        assertFalse(compatible(id = "ir.dicode.ping.tv"))
        assertFalse(compatible(code = 10L))
        assertFalse(compatible(code = 9L))
        assertFalse(compatible(version = "5.1.1"))
        assertFalse(compatible(version = "5.1.3"))
        assertFalse(compatible(version = null))
        assertFalse(compatible(current = setOf("other")))
        assertFalse(compatible(current = setOf("a", "extra")))
        assertFalse(compatible(old = emptySet(), current = emptySet()))
    }
}
