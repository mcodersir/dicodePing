package com.v2ray.ang.handler

import com.v2ray.ang.core.CoreNativeManager
import com.v2ray.ang.dto.GitHubRelease
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class UpdateCheckerPolicyTest {

    @Test
    fun sanitizeVersionTagStripsPrefixAndRejectsZeroOrInvalidVersions() {
        assertEquals("5.1.91", UpdateCheckerPolicy.sanitizeVersionTag("v5.1.91"))
        assertEquals("5.1.91", UpdateCheckerPolicy.sanitizeVersionTag("V5.1.91"))
        assertEquals("5.2.0-rc.1", UpdateCheckerPolicy.sanitizeVersionTag("  v5.2.0-rc.1 "))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag("0.0.0"))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag("v0.0.0"))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag("V0.0.0"))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag("Prerelease-Alpha"))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag(" "))
        assertNull(UpdateCheckerPolicy.sanitizeVersionTag(null))
    }

    @Test
    fun selectBestReleaseUsesSemanticVersionOrderingAndIgnoresZeroTags() {
        val releases = arrayOf(
            GitHubRelease(tagName = "v0.0.0", body = "", assets = emptyList(), prerelease = false, draft = false, publishedAt = "2026-12-12T10:00:00Z"),
            GitHubRelease(tagName = "V5.1.9", body = "", assets = emptyList(), prerelease = false, draft = false, publishedAt = "2026-12-10T10:00:00Z"),
            GitHubRelease(tagName = "v5.1.91", body = "", assets = emptyList(), prerelease = false, draft = false, publishedAt = "2026-12-11T10:00:00Z"),
            GitHubRelease(tagName = "v5.2.0-rc.1", body = "", assets = emptyList(), prerelease = true, draft = false, publishedAt = "2026-12-12T12:00:00Z"),
            GitHubRelease(tagName = "v5.9.0", body = "", assets = emptyList(), prerelease = false, draft = true, publishedAt = "2026-12-12T13:00:00Z"),
        )

        val stable = UpdateCheckerPolicy.selectBestRelease(releases, includePreRelease = false)
        assertNotNull(stable)
        assertEquals("v5.1.91", stable!!.tagName)

        val withPre = UpdateCheckerPolicy.selectBestRelease(releases, includePreRelease = true)
        assertNotNull(withPre)
        assertEquals("v5.2.0-rc.1", withPre!!.tagName)
    }

    @Test
    fun parseReleaseResponseHandlesSingleObjectAndArrayFallback() {
        val zeroLatest = """{"tag_name":"v0.0.0","body":"","assets":[],"prerelease":false,"draft":false}"""
        assertNull(UpdateCheckerPolicy.parseReleaseResponse(zeroLatest, includePreRelease = false))

        val arrayFallback = """
            [
              {"tag_name":"V5.1.9","body":"","assets":[],"prerelease":false,"draft":false,"published_at":"2026-12-01T00:00:00Z"},
              {"tag_name":"v5.1.91","body":"","assets":[],"prerelease":false,"draft":false,"published_at":"2026-12-12T00:00:00Z"}
            ]
        """.trimIndent()
        val parsed = UpdateCheckerPolicy.parseReleaseResponse(arrayFallback, includePreRelease = false)
        assertEquals("v5.1.91", parsed?.tagName)
    }

    @Test
    fun sanitizeLibVersionReplacesZeroAndUnknownWithAppVersion() {
        val fallback = com.v2ray.ang.BuildConfig.VERSION_NAME
        assertEquals(fallback, CoreNativeManager.sanitizeLibVersion("0.0.0"))
        assertEquals(fallback, CoreNativeManager.sanitizeLibVersion(""))
        assertEquals(fallback, CoreNativeManager.sanitizeLibVersion("Unknown"))
        assertEquals("25.10.15", CoreNativeManager.sanitizeLibVersion("25.10.15"))
    }
}
