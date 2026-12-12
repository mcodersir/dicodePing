package com.v2ray.ang.handler

import android.os.Build
import com.v2ray.ang.AppConfig
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.dto.CheckUpdateResult
import com.v2ray.ang.dto.GitHubRelease
import com.v2ray.ang.dto.UrlContentRequest
import com.v2ray.ang.extension.concatUrl
import com.v2ray.ang.util.HttpUtil
import com.v2ray.ang.util.JsonUtil
import com.v2ray.ang.util.LogUtil
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

internal object UpdateCheckerPolicy {
    fun sanitizeVersionTag(tagName: String?): String? {
        val stripped = tagName?.trim()?.removePrefix("v")?.removePrefix("V")?.trim().orEmpty()
        return stripped.takeIf { AndroidCoreStorePolicy.isValidNonZeroVersion(it) }
    }

    fun selectBestRelease(releases: Array<GitHubRelease>?, includePreRelease: Boolean): GitHubRelease? {
        if (releases == null) return null
        var best: GitHubRelease? = null
        var bestVersion: String? = null
        for (release in releases) {
            if (release.draft) continue
            if (!includePreRelease && release.prerelease) continue
            val version = sanitizeVersionTag(release.tagName) ?: continue
            if (bestVersion == null || ReleaseCompatibility.compareVersions(version, bestVersion) > 0) {
                best = release
                bestVersion = version
            }
        }
        return best
    }

    fun parseReleaseResponse(responseBody: String, includePreRelease: Boolean): GitHubRelease? {
        val trimmed = responseBody.trimStart()
        if (trimmed.startsWith("[")) {
            return selectBestRelease(
                JsonUtil.fromJsonSafe(trimmed, Array<GitHubRelease>::class.java),
                includePreRelease,
            )
        }
        val single = JsonUtil.fromJsonSafe(trimmed, GitHubRelease::class.java) ?: return null
        if (single.draft) return null
        if (!includePreRelease && single.prerelease) return null
        if (sanitizeVersionTag(single.tagName) == null) return null
        return single
    }
}

object UpdateCheckerManager {
    private fun fetchWithProxyFallback(url: String, userAgent: String): String? {
        val direct = HttpUtil.getUrlContent(
            UrlContentRequest(
                url = url,
                timeout = 15000,
                userAgent = userAgent,
            )
        )
        if (!direct.isNullOrEmpty()) return direct
        val httpPort = SettingsManager.getHttpPort()
        if (httpPort <= 0) return null
        return HttpUtil.getUrlContent(
            UrlContentRequest(
                url = url,
                timeout = 15000,
                httpPort = httpPort,
                proxyUsername = SettingsManager.getSocksUsername(),
                proxyPassword = SettingsManager.getSocksPassword(),
                userAgent = userAgent,
            )
        )?.takeIf { it.isNotEmpty() }
    }

    suspend fun checkForUpdate(includePreRelease: Boolean = false): CheckUpdateResult = withContext(Dispatchers.IO) {
        val userAgent = "DicodePing/${BuildConfig.VERSION_NAME}"
        val primaryUrl = if (includePreRelease) {
            "${AppConfig.APP_API_URL}?per_page=10"
        } else {
            AppConfig.APP_API_URL.concatUrl("latest")
        }

        var response = fetchWithProxyFallback(primaryUrl, userAgent)
        var latestRelease = response?.let { UpdateCheckerPolicy.parseReleaseResponse(it, includePreRelease) }

        // GitHub's `/latest` endpoint intentionally excludes prereleases and can
        // return 404 while a project is prerelease-only (or if `/latest` points to 0.0.0).
        // Fall back to `/releases?per_page=10` so the update page remains usable.
        if (latestRelease == null && !includePreRelease) {
            val fallbackUrl = "${AppConfig.APP_API_URL}?per_page=10"
            response = fetchWithProxyFallback(fallbackUrl, userAgent)
            latestRelease = response?.let { UpdateCheckerPolicy.parseReleaseResponse(it, includePreRelease = false) }
        }

        if (response.isNullOrEmpty() && latestRelease == null) {
            throw IllegalStateException("Failed to reach the update service")
        }
        if (latestRelease == null) {
            return@withContext CheckUpdateResult(hasUpdate = false)
        }

        val latestVersion = UpdateCheckerPolicy.sanitizeVersionTag(latestRelease.tagName)
            ?: return@withContext CheckUpdateResult(hasUpdate = false)
        LogUtil.i(
            AppConfig.TAG,
            "Found new version: $latestVersion (current: ${BuildConfig.VERSION_NAME})"
        )

        return@withContext if (compareVersions(latestVersion, BuildConfig.VERSION_NAME) > 0) {
            val downloadUrl = getDownloadUrl(latestRelease, Build.SUPPORTED_ABIS[0])
            CheckUpdateResult(
                hasUpdate = true,
                latestVersion = latestVersion,
                releaseNotes = latestRelease.body,
                downloadUrl = downloadUrl,
                isPreRelease = latestRelease.prerelease
            )
        } else {
            CheckUpdateResult(hasUpdate = false)
        }
    }

    private fun compareVersions(version1: String, version2: String): Int = ReleaseCompatibility.compareVersions(version1, version2)

    private fun getDownloadUrl(release: GitHubRelease, abi: String): String {
        // Release assets are product-branded and distribution-neutral. Prefer the
        // exact ABI, then universal, and finally any APK as a safe last resort.
        val name = ReleaseCompatibility.selectApk(release.assets.map { it.name }, abi, BuildConfig.TV_BUILD)
        val asset = release.assets.firstOrNull { it.name == name }

        return asset?.browserDownloadUrl
            ?: throw IllegalStateException("No compatible APK found")
    }
}
