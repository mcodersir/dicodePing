package com.v2ray.ang.handler

import com.v2ray.ang.ui.settings.OptionalCoreOffer
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.io.File
import java.nio.file.Files
import java.security.MessageDigest

class AndroidCoreStoreManagerTest {

    @Test
    fun parsesGeoReleaseWithDigestsAndChecksumsUrl() {
        val digestA = "a".repeat(64)
        val digestB = "b".repeat(64)
        val json = """
            {
              "tag_name": "2026.12.11",
              "assets": [
                {
                  "name": "geoip.dat",
                  "browser_download_url": "https://github.com/FDeghy/Iran-v2ray-rules/releases/download/2026.12.11/geoip.dat",
                  "size": 4096,
                  "digest": "sha256:$digestA"
                },
                {
                  "name": "geosite.dat",
                  "browser_download_url": "https://github.com/FDeghy/Iran-v2ray-rules/releases/download/2026.12.11/geosite.dat",
                  "size": 8192,
                  "digest": "$digestB"
                },
                {
                  "name": "iran.dat",
                  "browser_download_url": "https://github.com/FDeghy/Iran-v2ray-rules/releases/download/2026.12.11/iran.dat",
                  "size": 2048
                },
                {
                  "name": "sha256sum.txt",
                  "browser_download_url": "https://github.com/FDeghy/Iran-v2ray-rules/releases/download/2026.12.11/sha256sum.txt"
                }
              ]
            }
        """.trimIndent()

        val parsed = AndroidCoreStorePolicy.parseGeoReleaseJson(json)
        assertNotNull(parsed)
        assertEquals("2026.12.11", parsed!!.tagName)
        assertEquals(3, parsed.assets.size)
        assertEquals("geoip.dat", parsed.assets[0].fileName)
        assertEquals(digestA, parsed.assets[0].expectedSha256)
        assertEquals(4096L, parsed.assets[0].expectedSize)
        assertEquals("geosite.dat", parsed.assets[1].fileName)
        assertEquals(digestB, parsed.assets[1].expectedSha256)
        assertEquals("iran.dat", parsed.assets[2].fileName)
        assertNull(parsed.assets[2].expectedSha256)
        assertEquals(
            "https://github.com/FDeghy/Iran-v2ray-rules/releases/download/2026.12.11/sha256sum.txt",
            parsed.checksumAssetUrl,
        )
    }

    @Test
    fun parseChecksumsTextMatchesCaseInsensitiveFileName() {
        val expected = "0123456789abcdef".repeat(4)
        val text = """
            ${"f".repeat(64)}  other.dat
            $expected *iran.dat
        """.trimIndent()
        assertEquals(expected, AndroidCoreStorePolicy.parseChecksumsText(text, "iran.dat"))
        assertNull(AndroidCoreStorePolicy.parseChecksumsText(text, "missing.dat"))
    }

    @Test
    fun parsesAppReleasesRespectingDraftAndPrerelease() {
        val json = """
            [
              {"tag_name": "v0.0.0", "draft": false, "prerelease": false},
              {"tag_name": "Prerelease-Alpha", "draft": false, "prerelease": true},
              {"tag_name": "v5.2.0-rc.1", "draft": false, "prerelease": true},
              {"tag_name": "v5.3.0", "draft": true, "prerelease": false},
              {"tag_name": "v5.1.9", "draft": false, "prerelease": false},
              {"tag_name": "v5.1.8", "draft": false, "prerelease": false}
            ]
        """.trimIndent()

        val stableOnly = AndroidCoreStorePolicy.parseAppReleasesJson(json, includePreRelease = false)
        assertEquals("5.1.9", stableOnly?.version)

        val withPre = AndroidCoreStorePolicy.parseAppReleasesJson(json, includePreRelease = true)
        assertEquals("5.2.0-rc.1", withPre?.version)

        assertFalse(AndroidCoreStorePolicy.isValidNonZeroVersion("0.0.0"))
        assertFalse(AndroidCoreStorePolicy.isValidNonZeroVersion("Prerelease-Alpha"))
        assertTrue(AndroidCoreStorePolicy.isValidNonZeroVersion("1.19.34"))
        assertEquals(
            CoreStoreState.BUNDLED_READY,
            AndroidCoreStorePolicy.evaluateBundledCoreState(true, "5.1.9", "0.0.0"),
        )
    }

    @Test
    fun evaluatesGeoBundledAndSplitStates() {
        assertEquals(
            CoreStoreState.NOT_INSTALLED,
            AndroidCoreStorePolicy.evaluateGeoState(false, null, "2026.12.11"),
        )
        assertEquals(
            CoreStoreState.UPDATE_AVAILABLE,
            AndroidCoreStorePolicy.evaluateGeoState(true, "bundled", "2026.12.11"),
        )
        assertEquals(
            CoreStoreState.UP_TO_DATE,
            AndroidCoreStorePolicy.evaluateGeoState(true, "2026.12.11", "2026.12.11"),
        )
        assertEquals(
            CoreStoreState.REQUIRES_FULL_APK,
            AndroidCoreStorePolicy.evaluateBundledCoreState(false, "5.1.9", "5.1.9"),
        )
        assertEquals(
            CoreStoreState.BUNDLED_READY,
            AndroidCoreStorePolicy.evaluateBundledCoreState(true, "5.1.9", "5.1.9"),
        )
        assertEquals(
            CoreStoreState.UPDATE_AVAILABLE,
            AndroidCoreStorePolicy.evaluateBundledCoreState(true, "5.1.9", "5.2.0"),
        )
        assertEquals(
            CoreStoreState.SPLIT_AVAILABLE,
            AndroidCoreStorePolicy.evaluateSplitCoreState(OptionalCoreOffer.AVAILABLE, false, "5.1.9", "5.1.9"),
        )
        assertEquals(
            CoreStoreState.BUNDLED_READY,
            AndroidCoreStorePolicy.evaluateSplitCoreState(OptionalCoreOffer.INSTALLED, true, "5.1.9", "5.1.9"),
        )
    }

    @Test
    fun approvedDownloadUrlsRejectInsecureOrUntrustedHosts() {
        assertTrue(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://github.com/FDeghy/Iran-v2ray-rules/releases/latest/download/geoip.dat"))
        assertTrue(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://objects.githubusercontent.com/github-production-release-asset/123"))
        assertTrue(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://github-releases.githubusercontent.com/123/geoip.dat"))
        assertTrue(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://media.githubusercontent.com/media/123/geoip.dat"))
        assertFalse(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("http://github.com/a/b"))
        assertFalse(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://evil.example.com/geoip.dat"))
        assertFalse(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://github.com/a/../b"))
        assertFalse(AndroidCoreStorePolicy.isApprovedGeoDownloadUrl("https://user@github.com/a/b"))
    }

    @Test
    fun summarizeUpdatesSurfacesAppUpdateWithoutSplit() {
        val bundledUpdate = CoreStoreItem(
            id = "xray",
            kind = CoreStoreItemKind.BUNDLED_CORE,
            titleRes = 0,
            subtitleRes = 0,
            installedVersion = "5.1.9",
            latestVersion = "5.1.91",
            pinnedVersion = "5.1.9",
            state = CoreStoreState.UPDATE_AVAILABLE,
        )
        val summary = AndroidCoreStorePolicy.summarizeUpdates(listOf(bundledUpdate))
        assertNotNull(summary)
        assertEquals("5.1.91", summary!!.appUpdateVersion)
        assertFalse(summary.splitAvailable)
        assertEquals(1, summary.updatableCount)
        assertTrue(ReleaseCompatibility.compareVersions("5.1.91", "5.1.9") > 0)
    }

    @Test
    fun verifiesPayloadSha256BoundsHtmlRejectionAndAtomicReplace() {
        val dir = Files.createTempDirectory("core-store-test").toFile()
        try {
            val payload = ByteArray(4096) { (it % 251).toByte() }
            val sha = MessageDigest.getInstance("SHA-256").digest(payload).joinToString("") { "%02x".format(it) }

            val validFile = File(dir, "valid.dat").apply { writeBytes(payload) }
            assertTrue(AndroidCoreStorePolicy.verifyDownloadedAsset(validFile, payload.size.toLong(), sha))
            assertFalse(AndroidCoreStorePolicy.verifyDownloadedAsset(validFile, payload.size.toLong(), "0".repeat(64)))
            assertFalse(AndroidCoreStorePolicy.verifyDownloadedAsset(validFile, 9999L, sha))

            val htmlFile = File(dir, "html.dat").apply {
                writeText("<!DOCTYPE html><html><body>error</body></html>" + "x".repeat(2048))
            }
            assertFalse(AndroidCoreStorePolicy.verifyDownloadedAsset(htmlFile, 0L, null))

            val tinyFile = File(dir, "tiny.dat").apply { writeBytes(ByteArray(128)) }
            assertFalse(AndroidCoreStorePolicy.verifyDownloadedAsset(tinyFile, 0L, null))

            val target = File(dir, "geoip.dat").apply { writeBytes(ByteArray(10)) }
            assertTrue(AndroidCoreStorePolicy.atomicReplaceFile(validFile, target))
            assertTrue(target.isFile)
            assertEquals(payload.size.toLong(), target.length())
            assertFalse(validFile.exists())
        } finally {
            dir.deleteRecursively()
        }
    }
}
