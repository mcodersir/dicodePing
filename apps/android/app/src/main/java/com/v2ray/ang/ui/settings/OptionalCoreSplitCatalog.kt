package com.v2ray.ang.ui.settings

import android.content.Context
import android.content.pm.PackageManager
import android.os.Build
import android.os.Process
import java.io.DataInputStream
import java.io.File
import java.security.MessageDigest
import org.json.JSONObject
import org.json.JSONTokener

internal data class OptionalSplitArtifact(val pin: OptionalSplitPin, val releaseTag: String, val asset: String)
internal data class OptionalSplitCatalog(val applicationId: String, val versionCode: Long,
                                         val version: String, val artifacts: List<OptionalSplitArtifact>)
internal enum class OptionalCoreOffer { INSTALLED, AVAILABLE, INCOMPATIBLE, NOT_PUBLISHED }
internal data class OptionalCoreChoice(val offer: OptionalCoreOffer, val artifact: OptionalSplitArtifact? = null)

internal object OptionalCoreSplitCatalogReader {
    private const val CATALOG = "dicode/optional-cores/v1.json"
    private const val MAX_JSON = 16 * 1024
    private val top = setOf("schema", "applicationId", "versionCode", "version", "releaseTag", "cores")
    private val record = setOf("core", "abi", "minSdk", "splitName", "bytes", "sha256", "asset")
    private val versionPattern = Regex("""[0-9]+\.[0-9]+\.[0-9]+""")
    private val shaPattern = Regex("[0-9a-f]{64}")
    private val nativeFiles = listOf("libaether.so", "libpsiphon-tunnel-core.so", "liblyrebird.so")

    @Suppress("DEPRECATION")
    fun choose(context: Context): OptionalCoreChoice {
        val incompatible = OptionalCoreChoice(OptionalCoreOffer.INCOMPATIBLE)
        val missing = OptionalCoreChoice(OptionalCoreOffer.NOT_PUBLISHED)
        if (context.packageName != OptionalCoreSplitPolicy.APPLICATION_ID) return incompatible
        val pm = context.packageManager
        val app = try {
            pm.getPackageInfo(context.packageName, PackageManager.GET_SIGNING_CERTIFICATES)
        } catch (_: PackageManager.NameNotFoundException) {
            return incompatible
        }
        // Re-query installer-owned metadata, not ApplicationInfo cached before a split update.
        val nativeDir = app.applicationInfo?.nativeLibraryDir ?: return incompatible
        if (nativeFiles.all { name -> File(nativeDir, name).let { it.isFile && it.canExecute() } })
            return OptionalCoreChoice(OptionalCoreOffer.INSTALLED)
        val abi = runCatching {
            DataInputStream(File(nativeDir, "libdicodefox.so").inputStream()).use {
                val header = ByteArray(20)
                it.readFully(header)
                OptionalCoreSplitPolicy.baseAbi(header, Process.is64Bit())
            }
        }.getOrNull() ?: return incompatible
        if (Build.VERSION.SDK_INT < 29 || abi !in OptionalCoreSplit.AETHER.supportedAbis) return incompatible

        val catalog = runCatching {
            context.assets.open(CATALOG).use { input ->
                val buffer = ByteArray(MAX_JSON + 1)
                var n = 0
                while (n < buffer.size) {
                    val read = input.read(buffer, n, buffer.size - n)
                    if (read < 0) break
                    require(read > 0)
                    n += read
                }
                check(n in 1..MAX_JSON)
                parse(String(buffer, 0, n, Charsets.UTF_8))
            }
        }.getOrNull() ?: return missing
        if (catalog.version != app.versionName || catalog.versionCode != app.longVersionCode) return missing
        val signerDigests = app.signingInfo?.apkContentsSigners.orEmpty().map { signature ->
            MessageDigest.getInstance("SHA-256").digest(signature.toByteArray()).joinToString("") { "%02x".format(it) }
        }.toSet()
        val entry = catalog.artifacts.singleOrNull { it.pin.abi == abi } ?: return missing
        if (!OptionalCoreSplitPolicy.eligible(entry.pin, Build.VERSION.SDK_INT, app.packageName,
                app.longVersionCode, abi, signerDigests)) return missing
        return OptionalCoreChoice(OptionalCoreOffer.AVAILABLE, entry)
    }

    internal fun parse(raw: String): OptionalSplitCatalog? = runCatching {
        require(raw.length in 1..MAX_JSON)
        val lexer = JSONTokener(raw)
        val json = lexer.nextValue() as JSONObject
        require(lexer.nextClean() == 0.toChar())
        require(json.keys().asSequence().toSet() == top && json.longExact("schema") == 1L)
        val app = json.textExact("applicationId")
        require(app == OptionalCoreSplitPolicy.APPLICATION_ID)
        val version = json.textExact("version")
        require(versionPattern.matches(version))
        val code = json.longExact("versionCode")
        require(code in 1..Int.MAX_VALUE)
        val tag = json.textExact("releaseTag")
        val stable515 = version == "5.1.5" && code == 55_100_500L && tag == "v5.1.5"
        val stable514 = version == "5.1.4" && code == 55_100_400L && tag == "v5.1.4"
        val matchingRc = Regex("v" + Regex.escape(version) + """-rc\.[1-9][0-9]{0,5}""").matches(tag)
        require(stable515 || stable514 || matchingRc)
        val entries = json.getJSONArray("cores")
        require(entries.length() in 1..OptionalCoreSplit.AETHER.supportedAbis.size)
        val seen = mutableSetOf<String>()
        val artifacts = (0 until entries.length()).map { index ->
            val item = entries.getJSONObject(index)
            require(item.keys().asSequence().toSet() == record)
            val abi = item.textExact("abi")
            require(abi in OptionalCoreSplit.AETHER.supportedAbis && seen.add(abi))
            val core = OptionalCoreSplit.AETHER
            require(item.textExact("core") == core.name && item.textExact("splitName") == core.splitName &&
                item.longExact("minSdk") == 29L)
            val asset = item.textExact("asset")
            require(asset == "DicodePing-${version}-android-aether-${abi}.apk")
            val digest = item.textExact("sha256")
            require(shaPattern.matches(digest))
            val pin = OptionalSplitPin(core, abi, 29, app, code, item.longExact("bytes"),
                digest.chunked(2).map { it.toInt(16).toByte() }.toByteArray())
            require(OptionalCoreSplitPolicy.eligible(pin, 29, app, code, abi,
                setOf(OptionalCoreSplitPolicy.OFFICIAL_SIGNER_SHA256)))
            OptionalSplitArtifact(pin, tag, asset)
        }
        OptionalSplitCatalog(app, code, version, artifacts)
    }.getOrNull()

    private fun JSONObject.textExact(key: String) = get(key) as String
    private fun JSONObject.longExact(key: String): Long = when (val value = get(key)) {
        is Int -> value.toLong()
        is Long -> value
        else -> error("Invalid catalog value")
    }
}
