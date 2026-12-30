package com.v2ray.ang.ui.settings

import java.net.URI
import org.junit.Assert.*
import org.junit.Test

class OptionalCoreSplitCatalogTest {
    private val digest = "d".repeat(64)
    private val artifact = """
        {"core":"AETHER","abi":"arm64-v8a","minSdk":29,"splitName":"dicode_aether",
         "bytes":4096,"sha256":"$digest","asset":"DicodePing-5.1.3-android-aether-arm64-v8a.apk"}
    """.trimIndent()
    private val catalog = """
        {"schema":1,"applicationId":"ir.dicode.ping.fdroid","versionCode":55100300,
         "version":"5.1.3","releaseTag":"v5.1.3-rc.1","cores":[$artifact]}
    """.trimIndent()

    @Test
    fun signedCatalogMustDescribeThisExactReleaseAndKnownSplitShape() {
        val trusted = OptionalCoreSplitCatalogReader.parse(catalog)!!
        assertEquals(55_100_300L, trusted.versionCode)
        assertEquals("arm64-v8a", trusted.artifacts.single().pin.abi)
        assertEquals("v5.1.3-rc.1", trusted.artifacts.single().releaseTag)
        val invalid = listOf(
            catalog.replace("v5.1.3-rc.1", "v5.1.4-rc.1"),
            catalog.replace("v5.1.3-rc.1", "v5.1.3-rc.1/../x"),
            catalog.replace("v5.1.3-rc.1", "v5.1.3"),
            catalog.replace("ir.dicode.ping.fdroid", "ir.dicode.ping"),
            catalog.replace("dicode_aether", "base"),
            catalog.replace("arm64-v8a", "x86"),
            catalog.replace("\"cores\":[", "\"cores\":[$artifact,"),
            catalog.replace("4096", "4096.5"),
            catalog.replace("4096", "201326593"),
            catalog.replace(digest, ".."),
            catalog.replace("DicodePing-5.1.3-android-aether", "../foreign"),
        )
        invalid.forEach { assertNull(it, OptionalCoreSplitCatalogReader.parse(it)) }
        assertNull(OptionalCoreSplitCatalogReader.parse(""))
        assertNull(OptionalCoreSplitCatalogReader.parse(catalog + " {}"))
    }

    @Test
    fun stableCatalogRequiresExact515AppIdentityAndBuildCode() {
        val stable5193 = catalog.replace("v5.1.3-rc.1", "v5.1.93")
            .replace("5.1.3", "5.1.93").replace("55100300", "55109300")
        assertEquals("v5.1.93", OptionalCoreSplitCatalogReader.parse(stable5193)!!.artifacts.single().releaseTag)
        val stable5195 = catalog.replace("v5.1.3-rc.1", "v5.1.95")
            .replace("5.1.3", "5.1.95").replace("55100300", "55109500")
        assertEquals("v5.1.95", OptionalCoreSplitCatalogReader.parse(stable5195)!!.artifacts.single().releaseTag)
        val stable5196 = catalog.replace("v5.1.3-rc.1", "v5.1.96")
            .replace("5.1.3", "5.1.96").replace("55100300", "55109600")
        assertEquals("v5.1.96", OptionalCoreSplitCatalogReader.parse(stable5196)!!.artifacts.single().releaseTag)
        val stable5197 = catalog.replace("v5.1.3-rc.1", "v5.1.97")
            .replace("5.1.3", "5.1.97").replace("55100300", "55109700")
        assertEquals("v5.1.97", OptionalCoreSplitCatalogReader.parse(stable5197)!!.artifacts.single().releaseTag)
        val stable5194 = catalog.replace("v5.1.3-rc.1", "v5.1.94")
            .replace("5.1.3", "5.1.94").replace("55100300", "55109400")
        assertEquals("v5.1.94", OptionalCoreSplitCatalogReader.parse(stable5194)!!.artifacts.single().releaseTag)
        val stable5192 = catalog.replace("v5.1.3-rc.1", "v5.1.92")
            .replace("5.1.3", "5.1.92").replace("55100300", "55109200")
        assertEquals("v5.1.92", OptionalCoreSplitCatalogReader.parse(stable5192)!!.artifacts.single().releaseTag)
        val stable5191 = catalog.replace("v5.1.3-rc.1", "v5.1.91")
            .replace("5.1.3", "5.1.91").replace("55100300", "55109100")
        assertEquals("v5.1.91", OptionalCoreSplitCatalogReader.parse(stable5191)!!.artifacts.single().releaseTag)
        val stable519 = catalog.replace("v5.1.3-rc.1", "v5.1.9")
            .replace("5.1.3", "5.1.9").replace("55100300", "55100900")
        assertEquals("v5.1.9", OptionalCoreSplitCatalogReader.parse(stable519)!!.artifacts.single().releaseTag)
        val stable = catalog.replace("v5.1.3-rc.1", "v5.1.5")
            .replace("5.1.3", "5.1.5").replace("55100300", "55100500")
        assertEquals("v5.1.5", OptionalCoreSplitCatalogReader.parse(stable)!!.artifacts.single().releaseTag)
        assertNull(OptionalCoreSplitCatalogReader.parse(stable.replace("55100500", "55100400")))
        assertNull(OptionalCoreSplitCatalogReader.parse(stable.replace("v5.1.5", "v5.1.6")))
        assertNull(OptionalCoreSplitCatalogReader.parse(stable.replace("v5.1.5", "v5.1.5/other")))
        assertNull(OptionalCoreSplitCatalogReader.parse(stable.replace(
            "\"minSdk\":29", "\"minSdk\":29,\"applicationId\":\"ir.dicode.ping.fdroid\"",
        )))
    }

    @Test
    fun redirectPolicyIsExplicitHttpsAndHasNoAmbientUrl() {
        fun permits(url: String, initial: Boolean) = OptionalCoreSplitDelivery.permitted(URI(url), initial)
        assertTrue(permits("https://github.com/mcodersir/dicodePing/releases/download/v5.1.3-rc.1/a.apk", true))
        assertTrue(permits("https://release-assets.githubusercontent.com/release/a?token=fixture", false))
        assertTrue(permits("https://github-releases.githubusercontent.com/release/a?token=fixture", false))
        assertTrue(permits("https://media.githubusercontent.com/release/a?token=fixture", false))
        assertFalse(permits("http://release-assets.githubusercontent.com/release/a?token=fixture", false))
        assertFalse(permits("https://github.com/someone-else/dicodePing/releases/download/v5.1.3-rc.1/a.apk", true))
        assertFalse(permits("https://github.com:444/mcodersir/dicodePing/releases/download/v5.1.3-rc.1/a.apk", true))
        assertFalse(permits("https://user@release-assets.githubusercontent.com/release/a", false))
        assertFalse(permits("https://release-assets.githubusercontent.com.malicious.invalid/release/a", false))
    }
}
