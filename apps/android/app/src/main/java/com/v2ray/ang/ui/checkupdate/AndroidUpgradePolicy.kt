package com.v2ray.ang.ui.checkupdate

import java.net.URI

internal object AndroidUpgradePolicy {
    private val versionPattern = Regex("""[0-9]+\.[0-9]+\.[0-9]+(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?""")
    private val supportedTargets = setOf("arm64-v8a", "armeabi-v7a", "x86", "x86_64", "universal")

    fun officialAsset(downloadUrl: String, version: String, television: Boolean): Boolean {
        if (!versionPattern.matches(version)) return false
        val uri = runCatching { URI(downloadUrl) }.getOrNull() ?: return false
        if (uri.scheme != "https" || uri.host != "github.com" || uri.port != -1 ||
            uri.rawUserInfo != null || uri.rawQuery != null || uri.rawFragment != null
        ) return false
        val prefix = "/mcodersir/dicodePing/releases/download/v$version/DicodePing-$version-"
        val target = uri.rawPath.removePrefix(prefix)
        if (target == uri.rawPath || !target.endsWith(".apk")) return false
        val platformPrefix = if (television) "tv-" else ""
        if (!target.startsWith(platformPrefix)) return false
        return target.removePrefix(platformPrefix).removeSuffix(".apk") in supportedTargets
    }

    fun compatible(
        installedPackage: String,
        candidatePackage: String,
        installedVersionCode: Long,
        candidateVersionCode: Long,
        expectedVersion: String,
        candidateVersion: String?,
        installedSigners: Set<String>,
        candidateSigners: Set<String>,
    ): Boolean = installedPackage == candidatePackage &&
        candidateVersionCode > installedVersionCode &&
        candidateVersion == expectedVersion &&
        installedSigners.isNotEmpty() &&
        installedSigners == candidateSigners
}
