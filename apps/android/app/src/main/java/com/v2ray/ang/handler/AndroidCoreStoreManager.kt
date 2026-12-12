package com.v2ray.ang.handler

import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import com.google.gson.JsonParser
import com.v2ray.ang.AppConfig
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.CoreNativeManager
import com.v2ray.ang.dto.UrlContentRequest
import com.v2ray.ang.ui.settings.OptionalCoreOffer
import com.v2ray.ang.ui.settings.OptionalCoreSplitCatalogReader
import com.v2ray.ang.util.HttpUtil
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import okhttp3.Credentials
import okhttp3.OkHttpClient
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URI
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.Locale
import java.util.UUID
import java.util.concurrent.TimeUnit

enum class CoreStoreItemKind {
    GEO_RULES,
    OPTIONAL_SPLIT,
    BUNDLED_CORE,
}

enum class CoreStoreState {
    UP_TO_DATE,
    UPDATE_AVAILABLE,
    NOT_INSTALLED,
    BUNDLED_READY,
    SPLIT_AVAILABLE,
    REQUIRES_FULL_APK,
    CHECKING,
    DOWNLOADING,
    VERIFYING,
    ERROR,
}

data class GeoAssetSpec(
    val fileName: String,
    val downloadUrl: String,
    val expectedSha256: String? = null,
    val expectedSize: Long = 0L,
)

data class GeoReleaseInfo(
    val tagName: String,
    val assets: List<GeoAssetSpec>,
    val checksumAssetUrl: String? = null,
)

data class AppReleaseManifestInfo(
    val version: String,
    val tagName: String,
    val isPreRelease: Boolean,
)

data class CoreStoreItem(
    val id: String,
    val kind: CoreStoreItemKind,
    val titleRes: Int,
    val subtitleRes: Int,
    val installedVersion: String?,
    val latestVersion: String?,
    val pinnedVersion: String?,
    val state: CoreStoreState,
    val canDownloadInApp: Boolean = false,
    val requiresSplitInstall: Boolean = false,
    val requiresAppUpdate: Boolean = false,
    val progressFraction: Float? = null,
    val detailText: String? = null,
    val geoAssets: List<GeoAssetSpec> = emptyList(),
)

data class CoreUpdateSummary(
    val geoHasUpdate: Boolean,
    val geoTag: String?,
    val appUpdateVersion: String?,
    val splitAvailable: Boolean,
    val updatableCount: Int,
)

/**
 * Pure JVM-testable policy & parsing helpers for Android Core & Rules Store.
 */
internal object AndroidCoreStorePolicy {
    const val GEO_LATEST_API_URL = "https://api.github.com/repos/FDeghy/Iran-v2ray-rules/releases/latest"
    const val GEO_DOWNLOAD_BASE = "https://github.com/FDeghy/Iran-v2ray-rules/releases/latest/download/"
    const val APP_RELEASES_API_URL = "https://api.github.com/repos/mcodersir/dicodePing/releases?per_page=10"
    val GEO_FILE_NAMES = listOf("geoip.dat", "geosite.dat", "iran.dat")
    const val MIN_GEO_BYTES = 1024L
    const val MAX_GEO_BYTES = 128L * 1024 * 1024

    private val APPROVED_HOSTS = setOf(
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
        "github-releases.githubusercontent.com",
        "media.githubusercontent.com",
        "raw.githubusercontent.com",
    )
    private val SHA256_HEX_REGEX = Regex("^[0-9a-fA-F]{64}$")
    private val CHECKSUM_LINE_REGEX = Regex("""^\s*([0-9a-fA-F]{64})\s+[* ]?([^\s/\\]+)\s*$""")

    fun isApprovedGeoDownloadUrl(url: String): Boolean {
        val uri = runCatching { URI(url) }.getOrNull() ?: return false
        if (uri.scheme != "https" || uri.userInfo != null || uri.fragment != null) return false
        if (uri.port !in setOf(-1, 443)) return false
        val host = uri.host?.lowercase(Locale.ROOT) ?: return false
        if (host !in APPROVED_HOSTS) return false
        val path = uri.rawPath ?: return false
        return path.isNotEmpty() && !path.contains("..")
    }

    fun parseSha256HexFromDigest(digest: String?): String? {
        val raw = digest?.trim() ?: return null
        val candidate = if (raw.startsWith("sha256:", ignoreCase = true)) {
            raw.substringAfter(':').trim()
        } else {
            raw
        }
        return if (SHA256_HEX_REGEX.matches(candidate)) candidate.lowercase(Locale.ROOT) else null
    }

    fun parseChecksumsText(text: String, fileName: String): String? {
        for (line in text.lineSequence()) {
            val match = CHECKSUM_LINE_REGEX.matchEntire(line) ?: continue
            if (match.groupValues[2].equals(fileName, ignoreCase = true)) {
                return match.groupValues[1].lowercase(Locale.ROOT)
            }
        }
        return null
    }

    fun parseGeoReleaseJson(json: String): GeoReleaseInfo? = runCatching {
        val root = JsonParser.parseString(json).asJsonObject
        val tagName = root.get("tag_name")?.takeIf { !it.isJsonNull }?.asString?.trim().orEmpty()
        if (tagName.isBlank()) return null

        val assetsJson = root.getAsJsonArray("assets") ?: return null
        val byName = LinkedHashMap<String, GeoAssetSpec>()
        var checksumAssetUrl: String? = null

        for (element in assetsJson) {
            if (!element.isJsonObject) continue
            val obj = element.asJsonObject
            val name = obj.get("name")?.takeIf { !it.isJsonNull }?.asString?.trim().orEmpty()
            val url = obj.get("browser_download_url")?.takeIf { !it.isJsonNull }?.asString?.trim().orEmpty()
            if (name.isBlank() || !isApprovedGeoDownloadUrl(url)) continue

            val lower = name.lowercase(Locale.ROOT)
            if (lower in setOf("checksums.txt", "sha256sum.txt", "sha256sums.txt", "sha256.txt")) {
                checksumAssetUrl = url
                continue
            }

            if (GEO_FILE_NAMES.any { it.equals(name, ignoreCase = true) }) {
                val canonicalName = GEO_FILE_NAMES.first { it.equals(name, ignoreCase = true) }
                val size = obj.get("size")?.takeIf { !it.isJsonNull }?.asLong ?: 0L
                val digest = parseSha256HexFromDigest(obj.get("digest")?.takeIf { !it.isJsonNull }?.asString)
                byName[canonicalName] = GeoAssetSpec(
                    fileName = canonicalName,
                    downloadUrl = url,
                    expectedSha256 = digest,
                    expectedSize = size.coerceAtLeast(0L),
                )
            }
        }

        for (required in listOf("geoip.dat", "geosite.dat")) {
            if (!byName.containsKey(required)) {
                val fallbackUrl = GEO_DOWNLOAD_BASE + required
                if (isApprovedGeoDownloadUrl(fallbackUrl)) {
                    byName[required] = GeoAssetSpec(required, fallbackUrl)
                }
            }
        }

        val ordered = GEO_FILE_NAMES.mapNotNull { byName[it] }
        if (ordered.isEmpty()) return null
        GeoReleaseInfo(tagName = tagName, assets = ordered, checksumAssetUrl = checksumAssetUrl)
    }.getOrNull()

    fun isValidNonZeroVersion(version: String?): Boolean {
        val trimmed = version?.trim().orEmpty()
        if (trimmed.isBlank()) return false
        val digits = Regex("\\d+").findAll(trimmed).mapNotNull { it.value.toIntOrNull() }.toList()
        return digits.isNotEmpty() && digits.any { it > 0 }
    }

    fun parseAppReleasesJson(json: String, includePreRelease: Boolean): AppReleaseManifestInfo? = runCatching {
        val array = JsonParser.parseString(json).asJsonArray
        var best: AppReleaseManifestInfo? = null
        for (element in array) {
            if (!element.isJsonObject) continue
            val obj = element.asJsonObject
            val draft = obj.get("draft")?.takeIf { !it.isJsonNull }?.asBoolean ?: false
            if (draft) continue
            val prerelease = obj.get("prerelease")?.takeIf { !it.isJsonNull }?.asBoolean ?: false
            if (!includePreRelease && prerelease) continue
            val tag = obj.get("tag_name")?.takeIf { !it.isJsonNull }?.asString?.trim().orEmpty()
            val version = tag.removePrefix("v").removePrefix("V")
            if (!isValidNonZeroVersion(version)) continue
            val current = best
            if (current == null || ReleaseCompatibility.compareVersions(version, current.version) > 0) {
                best = AppReleaseManifestInfo(version = version, tagName = tag, isPreRelease = prerelease)
            }
        }
        best
    }.getOrNull()

    fun summarizeUpdates(
        items: List<CoreStoreItem>,
    ): CoreUpdateSummary? {
        val geo = items.firstOrNull { it.id == "geo" }
        val geoNeedsUpdate = geo != null &&
            (geo.state == CoreStoreState.UPDATE_AVAILABLE || geo.state == CoreStoreState.NOT_INSTALLED) &&
            !geo.latestVersion.isNullOrBlank()
        val splitAvailable = items.any { it.state == CoreStoreState.SPLIT_AVAILABLE }
        val appUpdateVersion = items
            .firstOrNull { it.kind == CoreStoreItemKind.BUNDLED_CORE && it.state == CoreStoreState.UPDATE_AVAILABLE }
            ?.latestVersion
            ?.takeIf { isValidNonZeroVersion(it) }
        // GeoIP/GeoSite auto-updates silently in background and must not trigger the user modal.
        val count = (if (splitAvailable) 1 else 0) + (if (appUpdateVersion != null) 1 else 0)
        if (count == 0) return null
        return CoreUpdateSummary(
            geoHasUpdate = geoNeedsUpdate,
            geoTag = geo?.latestVersion,
            appUpdateVersion = appUpdateVersion,
            splitAvailable = splitAvailable,
            updatableCount = count,
        )
    }

    fun evaluateGeoState(
        installedFilesPresent: Boolean,
        installedVersion: String?,
        latestVersion: String?,
    ): CoreStoreState {
        if (!installedFilesPresent) return CoreStoreState.NOT_INSTALLED
        if (latestVersion.isNullOrBlank()) return CoreStoreState.UP_TO_DATE
        if (installedVersion.isNullOrBlank()) return CoreStoreState.UPDATE_AVAILABLE
        return if (installedVersion.equals(latestVersion, ignoreCase = true)) {
            CoreStoreState.UP_TO_DATE
        } else {
            CoreStoreState.UPDATE_AVAILABLE
        }
    }

    fun evaluateBundledCoreState(
        binaryPresent: Boolean,
        installedAppVersion: String,
        latestAppVersion: String?,
    ): CoreStoreState {
        if (!binaryPresent) return CoreStoreState.REQUIRES_FULL_APK
        if (isValidNonZeroVersion(latestAppVersion) &&
            ReleaseCompatibility.compareVersions(latestAppVersion!!, installedAppVersion) > 0
        ) {
            return CoreStoreState.UPDATE_AVAILABLE
        }
        return CoreStoreState.BUNDLED_READY
    }

    fun evaluateSplitCoreState(
        splitOffer: OptionalCoreOffer?,
        binaryPresent: Boolean,
        installedAppVersion: String,
        latestAppVersion: String?,
    ): CoreStoreState {
        if (splitOffer == OptionalCoreOffer.AVAILABLE) return CoreStoreState.SPLIT_AVAILABLE
        if (binaryPresent || splitOffer == OptionalCoreOffer.INSTALLED) {
            return if (isValidNonZeroVersion(latestAppVersion) &&
                ReleaseCompatibility.compareVersions(latestAppVersion!!, installedAppVersion) > 0
            ) {
                CoreStoreState.UPDATE_AVAILABLE
            } else {
                CoreStoreState.BUNDLED_READY
            }
        }
        return CoreStoreState.REQUIRES_FULL_APK
    }

    fun looksLikeHtmlError(prefix: ByteArray, length: Int): Boolean {
        if (length <= 0) return true
        val sample = String(prefix, 0, length.coerceAtMost(256), Charsets.UTF_8)
            .trimStart()
            .lowercase(Locale.ROOT)
        return sample.startsWith("<!doctype") ||
            sample.startsWith("<html") ||
            sample.startsWith("<head") ||
            sample.startsWith("<?xml")
    }

    fun sha256Hex(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        val buffer = ByteArray(64 * 1024)
        file.inputStream().use { input ->
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                if (read > 0) digest.update(buffer, 0, read)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    fun verifyDownloadedAsset(file: File, expectedSize: Long, expectedSha256: String?): Boolean {
        if (!file.isFile) return false
        val length = file.length()
        if (length !in MIN_GEO_BYTES..MAX_GEO_BYTES) return false
        if (expectedSize > 0L && length != expectedSize) return false
        val prefix = ByteArray(256)
        val read = file.inputStream().use { it.read(prefix) }
        if (looksLikeHtmlError(prefix, read)) return false
        if (!expectedSha256.isNullOrBlank()) {
            val actual = sha256Hex(file)
            if (!actual.equals(expectedSha256, ignoreCase = true)) return false
        }
        return true
    }

    fun atomicReplaceFile(stagedFile: File, targetFile: File, executable: Boolean = false): Boolean {
        val parent = targetFile.parentFile ?: return false
        parent.mkdirs()
        val backupFile = File(parent, ".${targetFile.name}.${UUID.randomUUID()}.bak")
        val hadOriginal = targetFile.exists()
        return try {
            if (hadOriginal) {
                moveReplacing(targetFile, backupFile)
            }
            moveReplacing(stagedFile, targetFile)
            targetFile.setReadable(true, false)
            if (executable) {
                targetFile.setExecutable(true, false)
            }
            if (backupFile.exists()) {
                backupFile.delete()
            }
            true
        } catch (_: Exception) {
            if (!targetFile.exists() && backupFile.exists()) {
                runCatching { moveReplacing(backupFile, targetFile) }
            }
            false
        } finally {
            if (targetFile.exists() && backupFile.exists()) {
                backupFile.delete()
            }
        }
    }

    private fun moveReplacing(source: File, target: File) {
        try {
            Files.move(
                source.toPath(),
                target.toPath(),
                StandardCopyOption.REPLACE_EXISTING,
                StandardCopyOption.ATOMIC_MOVE,
            )
        } catch (_: AtomicMoveNotSupportedException) {
            Files.move(source.toPath(), target.toPath(), StandardCopyOption.REPLACE_EXISTING)
        } catch (_: IOException) {
            if (!source.renameTo(target)) {
                source.inputStream().use { input ->
                    target.outputStream().use { output -> input.copyTo(output) }
                }
                source.delete()
            }
        }
    }
}

object AndroidCoreStoreManager {
    const val PREF_GEO_RULES_VERSION = "pref_core_store_geo_version"
    const val PREF_GEO_RULES_UPDATED_AT = "pref_core_store_geo_updated_at"
    private const val PREF_GEO_RULES_CHECKED_AT = "pref_core_store_geo_checked_at"
    private const val GEO_AUTO_UPDATE_CHECK_INTERVAL_MS = 6L * 60L * 60L * 1000L
    private const val GEO_AUTO_UPDATE_INTERVAL_MS = 24L * 60L * 60L * 1000L

    private const val ID_GEO = "geo"
    private const val ID_XRAY = "xray"
    private const val ID_SINGBOX = "sing_box"
    private const val ID_AETHER = "aether"
    private const val ID_USQUE = "usque"

    suspend fun inspectCatalog(context: Context, checkRemote: Boolean): List<CoreStoreItem> =
        withContext(Dispatchers.IO) {
            val app = context.applicationContext
            val nativeDir = resolveNativeDir(app)
            val assetDir = File(Utils.userAssetPath(app))
            val geoIpFile = File(assetDir, AppConfig.GEOIP_DAT)
            val geoSiteFile = File(assetDir, AppConfig.GEOSITE_DAT)
            val geoFilesPresent = geoIpFile.isFile && geoIpFile.length() > AndroidCoreStorePolicy.MIN_GEO_BYTES &&
                geoSiteFile.isFile && geoSiteFile.length() > AndroidCoreStorePolicy.MIN_GEO_BYTES
            val installedGeoTag = if (geoFilesPresent) {
                MmkvManager.decodeSettingsString(PREF_GEO_RULES_VERSION)?.takeIf { it.isNotBlank() }
                    ?: "bundled"
            } else {
                null
            }

            val geoRelease = if (checkRemote) fetchLatestGeoRelease() else null
            val includePreRelease = MmkvManager.decodeSettingsBool(AppConfig.PREF_CHECK_UPDATE_PRE_RELEASE, false)
            val appRelease = if (checkRemote) fetchLatestAppRelease(includePreRelease) else null
            val remoteAppVersion = appRelease?.version?.takeIf { AndroidCoreStorePolicy.isValidNonZeroVersion(it) }

            val xrayRawVersion = runCatching { CoreNativeManager.getLibVersion() }.getOrDefault("Unknown")
            val xrayPresent = xrayRawVersion.isNotBlank() && xrayRawVersion != "Unknown" &&
                AndroidCoreStorePolicy.isValidNonZeroVersion(xrayRawVersion)
            val xrayDisplayVersion = if (xrayPresent) xrayRawVersion else BuildConfig.VERSION_NAME

            val singBoxPresent = hasExecutable(nativeDir, "libsingbox.so")
            val aetherPresent = hasExecutable(nativeDir, "libaether.so")
            val usquePresent = hasExecutable(nativeDir, "libusque.so")
            val splitChoice = runCatching { OptionalCoreSplitCatalogReader.choose(app) }.getOrNull()

            val geoState = AndroidCoreStorePolicy.evaluateGeoState(
                installedFilesPresent = geoFilesPresent,
                installedVersion = installedGeoTag,
                latestVersion = geoRelease?.tagName,
            )

            val xrayState = AndroidCoreStorePolicy.evaluateBundledCoreState(
                binaryPresent = true,
                installedAppVersion = BuildConfig.VERSION_NAME,
                latestAppVersion = remoteAppVersion,
            )
            val singBoxState = AndroidCoreStorePolicy.evaluateBundledCoreState(
                binaryPresent = singBoxPresent,
                installedAppVersion = BuildConfig.VERSION_NAME,
                latestAppVersion = remoteAppVersion,
            )
            val aetherState = AndroidCoreStorePolicy.evaluateSplitCoreState(
                splitOffer = splitChoice?.offer,
                binaryPresent = aetherPresent,
                installedAppVersion = BuildConfig.VERSION_NAME,
                latestAppVersion = remoteAppVersion,
            )
            val usqueState = AndroidCoreStorePolicy.evaluateBundledCoreState(
                binaryPresent = usquePresent,
                installedAppVersion = BuildConfig.VERSION_NAME,
                latestAppVersion = remoteAppVersion,
            )

            listOf(
                CoreStoreItem(
                    id = ID_GEO,
                    kind = CoreStoreItemKind.GEO_RULES,
                    titleRes = R.string.core_store_geo_title,
                    subtitleRes = R.string.core_store_geo_summary,
                    installedVersion = installedGeoTag,
                    latestVersion = geoRelease?.tagName,
                    pinnedVersion = null,
                    state = geoState,
                    canDownloadInApp = true,
                    geoAssets = geoRelease?.assets ?: defaultGeoAssets(),
                ),
                CoreStoreItem(
                    id = ID_AETHER,
                    kind = if (aetherState == CoreStoreState.SPLIT_AVAILABLE) {
                        CoreStoreItemKind.OPTIONAL_SPLIT
                    } else {
                        CoreStoreItemKind.BUNDLED_CORE
                    },
                    titleRes = R.string.core_store_aether_title,
                    subtitleRes = R.string.core_store_aether_summary,
                    installedVersion = if (aetherPresent || splitChoice?.offer == OptionalCoreOffer.INSTALLED) {
                        BuildConfig.VERSION_NAME
                    } else {
                        null
                    },
                    latestVersion = remoteAppVersion ?: BuildConfig.VERSION_NAME,
                    pinnedVersion = BuildConfig.VERSION_NAME,
                    state = aetherState,
                    requiresSplitInstall = aetherState == CoreStoreState.SPLIT_AVAILABLE,
                    requiresAppUpdate = aetherState == CoreStoreState.UPDATE_AVAILABLE ||
                        aetherState == CoreStoreState.REQUIRES_FULL_APK,
                ),
                CoreStoreItem(
                    id = ID_XRAY,
                    kind = CoreStoreItemKind.BUNDLED_CORE,
                    titleRes = R.string.core_store_xray_title,
                    subtitleRes = R.string.core_store_xray_summary,
                    installedVersion = xrayDisplayVersion,
                    latestVersion = remoteAppVersion ?: xrayDisplayVersion,
                    pinnedVersion = BuildConfig.VERSION_NAME,
                    state = xrayState,
                    requiresAppUpdate = xrayState == CoreStoreState.UPDATE_AVAILABLE,
                ),
                CoreStoreItem(
                    id = ID_SINGBOX,
                    kind = CoreStoreItemKind.BUNDLED_CORE,
                    titleRes = R.string.core_store_singbox_title,
                    subtitleRes = R.string.core_store_singbox_summary,
                    installedVersion = if (singBoxPresent) BuildConfig.VERSION_NAME else null,
                    latestVersion = remoteAppVersion ?: BuildConfig.VERSION_NAME,
                    pinnedVersion = BuildConfig.VERSION_NAME,
                    state = singBoxState,
                    requiresAppUpdate = singBoxState == CoreStoreState.UPDATE_AVAILABLE ||
                        singBoxState == CoreStoreState.REQUIRES_FULL_APK,
                ),
                CoreStoreItem(
                    id = ID_USQUE,
                    kind = CoreStoreItemKind.BUNDLED_CORE,
                    titleRes = R.string.core_store_usque_title,
                    subtitleRes = R.string.core_store_usque_summary,
                    installedVersion = if (usquePresent) BuildConfig.VERSION_NAME else null,
                    latestVersion = remoteAppVersion ?: BuildConfig.VERSION_NAME,
                    pinnedVersion = BuildConfig.VERSION_NAME,
                    state = usqueState,
                    requiresAppUpdate = usqueState == CoreStoreState.UPDATE_AVAILABLE ||
                        usqueState == CoreStoreState.REQUIRES_FULL_APK,
                ),
            )
        }

    suspend fun checkAvailableUpdates(context: Context): CoreUpdateSummary? =
        withContext(Dispatchers.IO) {
            runCatching {
                val items = inspectCatalog(context, checkRemote = true)
                AndroidCoreStorePolicy.summarizeUpdates(items)
            }.getOrNull()
        }

    suspend fun autoUpdateGeoRulesIfNeeded(context: Context): Boolean = withContext(Dispatchers.IO) {
        if (!MmkvManager.decodeSettingsBool(AppConfig.PREF_AUTO_UPDATE_GEO, true)) {
            return@withContext false
        }
        val app = context.applicationContext
        val assetDir = File(Utils.userAssetPath(app))
        val geoIpFile = File(assetDir, AppConfig.GEOIP_DAT)
        val geoSiteFile = File(assetDir, AppConfig.GEOSITE_DAT)
        val filesPresent = geoIpFile.isFile && geoIpFile.length() > AndroidCoreStorePolicy.MIN_GEO_BYTES &&
            geoSiteFile.isFile && geoSiteFile.length() > AndroidCoreStorePolicy.MIN_GEO_BYTES

        val now = System.currentTimeMillis()
        val lastUpdated = MmkvManager.decodeSettingsLong(PREF_GEO_RULES_UPDATED_AT, 0L)
        val lastChecked = MmkvManager.decodeSettingsLong(PREF_GEO_RULES_CHECKED_AT, 0L)
        if (filesPresent && (now - lastUpdated) < GEO_AUTO_UPDATE_INTERVAL_MS) {
            return@withContext false
        }
        if (filesPresent && (now - lastChecked) < GEO_AUTO_UPDATE_CHECK_INTERVAL_MS) {
            return@withContext false
        }
        MmkvManager.encodeSettings(PREF_GEO_RULES_CHECKED_AT, now)

        val geoItem = inspectCatalog(app, checkRemote = true).firstOrNull { it.id == ID_GEO }
            ?: return@withContext false
        if (geoItem.state != CoreStoreState.UPDATE_AVAILABLE && geoItem.state != CoreStoreState.NOT_INSTALLED) {
            return@withContext false
        }
        installOrUpdateGeoRules(app, geoItem) { _, _, _ -> }.isSuccess
    }

    suspend fun installOrUpdateGeoRules(
        context: Context,
        item: CoreStoreItem,
        onProgress: (Float, Boolean, String) -> Unit,
    ): Result<String> = withContext(Dispatchers.IO) {
        val coroutine = currentCoroutineContext()
        try {
            val release = fetchLatestGeoRelease()
            val assets = release?.assets?.takeIf { it.isNotEmpty() }
                ?: item.geoAssets.takeIf { it.isNotEmpty() }
                ?: defaultGeoAssets()
            val checksumsText = release?.checksumAssetUrl?.let { fetchTextWithFallback(it) }
            val resolvedAssets = assets.map { asset ->
                val expectedSha = asset.expectedSha256
                    ?: checksumsText?.let { AndroidCoreStorePolicy.parseChecksumsText(it, asset.fileName) }
                asset.copy(expectedSha256 = expectedSha)
            }

            val assetDirPath = Utils.userAssetPath(context)
            if (assetDirPath.isBlank()) {
                return@withContext Result.failure(IOException("User asset directory unavailable"))
            }
            val assetDir = File(assetDirPath).apply { mkdirs() }
            val stagedFiles = mutableListOf<Pair<File, File>>()
            val totalAssets = resolvedAssets.size.coerceAtLeast(1)

            try {
                resolvedAssets.forEachIndexed { index, asset ->
                    coroutine.ensureActive()
                    if (!AndroidCoreStorePolicy.isApprovedGeoDownloadUrl(asset.downloadUrl)) {
                        throw IOException("Unapproved download source for ${asset.fileName}")
                    }
                    val staged = File(assetDir, ".${asset.fileName}.${UUID.randomUUID()}.tmp")
                    val target = File(assetDir, asset.fileName)
                    stagedFiles += staged to target

                    val baseFraction = index.toFloat() / totalAssets.toFloat()
                    val slice = 1f / totalAssets.toFloat()

                    val ok = downloadWithProxyFallback(
                        url = asset.downloadUrl,
                        targetFile = staged,
                        expectedSize = asset.expectedSize,
                    ) { fraction ->
                        onProgress((baseFraction + fraction * slice * 0.85f).coerceIn(0f, 0.99f), false, asset.fileName)
                    }
                    if (!ok) {
                        throw IOException("Download failed for ${asset.fileName}")
                    }

                    onProgress((baseFraction + slice * 0.92f).coerceIn(0f, 0.99f), true, asset.fileName)
                    if (!AndroidCoreStorePolicy.verifyDownloadedAsset(staged, asset.expectedSize, asset.expectedSha256)) {
                        throw IOException("Verification failed for ${asset.fileName}")
                    }
                }

                stagedFiles.forEach { (staged, target) ->
                    if (!AndroidCoreStorePolicy.atomicReplaceFile(staged, target)) {
                        throw IOException("Failed to install ${target.name}")
                    }
                }
            } finally {
                stagedFiles.forEach { (staged, _) -> if (staged.exists()) staged.delete() }
            }

            val installedTag = release?.tagName?.takeIf { it.isNotBlank() }
                ?: item.latestVersion?.takeIf { it.isNotBlank() }
                ?: "latest"
            MmkvManager.encodeSettings(PREF_GEO_RULES_VERSION, installedTag)
            MmkvManager.encodeSettings(PREF_GEO_RULES_UPDATED_AT, System.currentTimeMillis())
            onProgress(1f, false, installedTag)
            Result.success(installedTag)
        } catch (cancelled: kotlinx.coroutines.CancellationException) {
            throw cancelled
        } catch (error: Exception) {
            LogUtil.e(AppConfig.TAG, "Geo rules update failed", error)
            Result.failure(error)
        }
    }

    private fun defaultGeoAssets(): List<GeoAssetSpec> = AndroidCoreStorePolicy.GEO_FILE_NAMES.map { name ->
        GeoAssetSpec(
            fileName = name,
            downloadUrl = AndroidCoreStorePolicy.GEO_DOWNLOAD_BASE + name,
        )
    }

    private fun fetchLatestGeoRelease(): GeoReleaseInfo? {
        val body = fetchTextWithFallback(AndroidCoreStorePolicy.GEO_LATEST_API_URL) ?: return null
        return AndroidCoreStorePolicy.parseGeoReleaseJson(body)
    }

    private fun fetchLatestAppRelease(includePreRelease: Boolean): AppReleaseManifestInfo? {
        val body = fetchTextWithFallback(AndroidCoreStorePolicy.APP_RELEASES_API_URL) ?: return null
        return AndroidCoreStorePolicy.parseAppReleasesJson(body, includePreRelease)
    }

    private fun fetchTextWithFallback(url: String): String? {
        val ua = "DicodePing/${BuildConfig.VERSION_NAME}"
        val direct = HttpUtil.getUrlContent(UrlContentRequest(url = url, timeout = 12_000, userAgent = ua))
        if (!direct.isNullOrBlank()) return direct
        val httpPort = SettingsManager.getHttpPort()
        if (httpPort <= 0) return null
        return HttpUtil.getUrlContent(
            UrlContentRequest(
                url = url,
                timeout = 12_000,
                httpPort = httpPort,
                proxyUsername = SettingsManager.getSocksUsername(),
                proxyPassword = SettingsManager.getSocksPassword(),
                userAgent = ua,
            ),
        )?.takeIf { it.isNotBlank() }
    }

    private suspend fun downloadWithProxyFallback(
        url: String,
        targetFile: File,
        expectedSize: Long,
        onProgress: (Float) -> Unit,
    ): Boolean {
        if (streamDownload(url, targetFile, expectedSize, httpPort = 0, null, null, onProgress)) {
            return true
        }
        if (targetFile.exists()) targetFile.delete()
        val httpPort = SettingsManager.getHttpPort()
        if (httpPort <= 0) return false
        return streamDownload(
            url = url,
            targetFile = targetFile,
            expectedSize = expectedSize,
            httpPort = httpPort,
            proxyUsername = SettingsManager.getSocksUsername(),
            proxyPassword = SettingsManager.getSocksPassword(),
            onProgress = onProgress,
        )
    }

    private suspend fun streamDownload(
        url: String,
        targetFile: File,
        expectedSize: Long,
        httpPort: Int,
        proxyUsername: String?,
        proxyPassword: String?,
        onProgress: (Float) -> Unit,
    ): Boolean {
        val coroutine = currentCoroutineContext()
        val builder = OkHttpClient.Builder()
            .connectTimeout(15_000, TimeUnit.MILLISECONDS)
            .readTimeout(30_000, TimeUnit.MILLISECONDS)
            .followRedirects(true)
            .followSslRedirects(true)
        if (httpPort > 0) {
            builder.proxy(Proxy(Proxy.Type.HTTP, InetSocketAddress(AppConfig.LOOPBACK, httpPort)))
            if (!proxyUsername.isNullOrBlank() && !proxyPassword.isNullOrBlank()) {
                builder.proxyAuthenticator { _, response ->
                    if (response.request.header("Proxy-Authorization") != null) {
                        null
                    } else {
                        response.request.newBuilder()
                            .header("Proxy-Authorization", Credentials.basic(proxyUsername, proxyPassword))
                            .build()
                    }
                }
            }
        }
        val request = Request.Builder()
            .url(url)
            .get()
            .header("User-Agent", "DicodePing/${BuildConfig.VERSION_NAME}")
            .header("Connection", "close")
            .build()
        return try {
            builder.build().newCall(request).execute().use { response ->
                if (!response.isSuccessful) return false
                if (!AndroidCoreStorePolicy.isApprovedGeoDownloadUrl(response.request.url.toString())) return false
                val body = response.body
                val total = if (expectedSize > 0L) expectedSize else body.contentLength().coerceAtLeast(0L)
                if (total > AndroidCoreStorePolicy.MAX_GEO_BYTES) return false

                var copied = 0L
                var lastPct = -1
                val buffer = ByteArray(64 * 1024)
                body.byteStream().use { input ->
                    targetFile.outputStream().use { output ->
                        while (true) {
                            coroutine.ensureActive()
                            val n = input.read(buffer)
                            if (n < 0) break
                            if (n == 0) continue
                            copied += n
                            if (copied > AndroidCoreStorePolicy.MAX_GEO_BYTES) {
                                throw IOException("Payload exceeded max allowed bytes")
                            }
                            output.write(buffer, 0, n)
                            if (total > 0L) {
                                val pct = ((copied * 100L) / total).toInt().coerceIn(0, 100)
                                if (pct != lastPct) {
                                    lastPct = pct
                                    onProgress(pct / 100f)
                                }
                            }
                        }
                    }
                }
                true
            }
        } catch (cancelled: kotlinx.coroutines.CancellationException) {
            throw cancelled
        } catch (e: Exception) {
            LogUtil.w(AppConfig.TAG, "Stream download failed for $url: ${e.message}")
            false
        }
    }

    @Suppress("DEPRECATION")
    private fun resolveNativeDir(context: Context): String? = try {
        val info = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            context.packageManager.getApplicationInfo(
                context.packageName,
                PackageManager.ApplicationInfoFlags.of(0L),
            )
        } else {
            context.packageManager.getApplicationInfo(context.packageName, 0)
        }
        info.nativeLibraryDir
    } catch (_: Exception) {
        context.applicationInfo?.nativeLibraryDir
    }

    private fun hasExecutable(nativeDir: String?, fileName: String): Boolean {
        if (nativeDir.isNullOrBlank()) return false
        val file = File(nativeDir, fileName)
        return file.isFile && file.canExecute()
    }
}
