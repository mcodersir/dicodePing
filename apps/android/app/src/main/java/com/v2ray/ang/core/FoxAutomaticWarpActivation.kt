package com.v2ray.ang.core

import android.content.Context
import android.net.VpnService
import android.os.Process
import android.os.SystemClock
import android.system.Os
import android.system.OsConstants
import android.util.AtomicFile
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.InputStream
import java.net.InetAddress

/** Only signed installation capability, a previously enrolled identity and fresh helper locations. */
internal object FoxAutomaticWarpActivation {
    private const val TTL_MS = 30 * 60 * 1000L
    private const val MAX_CACHE = 256 * 1024
    private const val MAX_ROWS = 2048
    private const val OPTION = "fox-auto-warp-opt-in-v1"
    private const val ACTIVE_ROUTE = "fox-auto-warp-route-v1"
    private const val ACTIVE_SESSION = "fox-live-session-v1"
    private const val LOCATIONS = "fox-auto-warp-locations-v1"
    private val countryPattern = Regex("REC|[A-Z]{2}")
    private val labelPattern = Regex("[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?")

    /** Default off. Cross-process readers must open the private file afresh. */
    fun optedIn(context: Context): Boolean =
        read(context, OPTION, 1)?.contentEquals(byteArrayOf(1)) == true

    fun setOptIn(context: Context, enabled: Boolean): Boolean =
        write(context, OPTION, byteArrayOf(if (enabled) 1 else 0))

    /** Runtime observation from the daemon, never inferred from the setting. */
    fun publishActiveRoute(context: Context, route: String?) {
        when (route) {
            "fox-direct", "fox-via-warp" -> write(context, ACTIVE_ROUTE, route.toByteArray(Charsets.US_ASCII))
            else -> runCatching { AtomicFile(File(context.noBackupFilesDir, ACTIVE_ROUTE)).delete() }
        }
    }

    fun activeRoute(context: Context): String? =
        read(context, ACTIVE_ROUTE, 16)?.toString(Charsets.US_ASCII)
            ?.takeIf { it == "fox-direct" || it == "fox-via-warp" }

    /** A separate daemon-owned record identifies the actual helper, even if its route kind is unknown. */
    fun publishActiveSession(context: Context, session: FoxLiveSession?) {
        if (session != null) write(context, ACTIVE_SESSION, session.encode())
        else runCatching { AtomicFile(File(context.noBackupFilesDir, ACTIVE_SESSION)).delete() }
    }

    fun activeSession(context: Context): FoxLiveSession? = FoxLiveSession.decode(read(context, ACTIVE_SESSION, 200))

    /** Call only with the authenticated private Fox helper's successful locations response. */
    fun rememberTrustedLocations(context: Context, response: JSONObject): Boolean {
        if (response.opt("ok") != true) return false
        val locations = response.optJSONArray("locations") ?: return false
        val grouped = groupedAuthorities(locations)
        if (grouped.isEmpty()) return false
        val names = JSONObject()
        grouped.forEach { (country, authorities) -> names.put(country, JSONArray(authorities.sorted())) }
        val record = JSONObject().put("wall", System.currentTimeMillis()).put("elapsed", SystemClock.elapsedRealtime())
            .put("locations", names).toString().toByteArray(Charsets.UTF_8)
        return record.size <= MAX_CACHE && write(context, LOCATIONS, record)
    }

    private fun authorities(context: Context, country: String): Set<String> = runCatching {
        if (!countryPattern.matches(country)) return emptySet()
        val record = read(context, LOCATIONS, MAX_CACHE) ?: return emptySet()
        cachedAuthorities(record, country, System.currentTimeMillis(), SystemClock.elapsedRealtime())
    }.getOrDefault(emptySet())

    fun available(context: Context, country: String): Boolean =
        authorities(context, country).isNotEmpty() && FoxWarpInstall.pinnedDigest(context) != null && validIdentity(context)

    /** True when bundled WARP/MASQUE engines (Usque or Aether) or the owned-entry provider are present. */
    fun hasBundledWarpCores(context: Context): Boolean =
        AetherCoreManager.isUsqueSupported(context) ||
            AetherCoreManager.isSupported(context) ||
            FoxWarpInstall.pinnedDigest(context) != null

    /** True whenever any bundled core for Fox, WARP/MASQUE, Aether, or Psiphon exists in nativeLibraryDir. */
    fun isTransportPanelAvailable(context: Context): Boolean =
        hasBundledWarpCores(context) ||
            AetherCoreManager.isFoxSupported(context) ||
            AetherCoreManager.isPsiphonSupported(context)

    fun owner(service: android.app.Service, country: String): FoxAutomaticWarpOwner? {
        if (service !is VpnService || !optedIn(service)) return null
        val approved = authorities(service, country)
        if (approved.isEmpty()) return null
        val pin = FoxWarpInstall.pinnedDigest(service) ?: return null
        if (!validIdentity(service)) return null
        // Reviewed regular MASQUE gateway seed from the pinned upstream, not DNS/user input.
        val edge = InetAddress.getByAddress(byteArrayOf(162.toByte(), 159.toByte(), 198.toByte(), 1))
        return FoxAutomaticWarpOwner.create(service, pin, edge, approved)
    }

    fun validIdentity(context: Context): Boolean = runCatching {
        val root = context.noBackupFilesDir.canonicalFile
        val state = File(root, "fox-warp-entry")
        val identity = File(state, "masque.toml")
        if (state.canonicalFile != state || identity.canonicalFile != identity) return false
        val dir = Os.lstat(state.path)
        val file = Os.lstat(identity.path)
        if (!OsConstants.S_ISDIR(dir.st_mode) || dir.st_mode and 0x1ff != 0x1c0 ||
            !OsConstants.S_ISREG(file.st_mode) || file.st_mode and 0x1ff != 0x180 ||
            dir.st_uid != Process.myUid() || file.st_uid != Process.myUid() ||
            file.st_nlink != 1L || file.st_size !in 1L..FoxOwnedEnrollmentFrames.MAX_IDENTITY_BYTES.toLong()) return false
        val bytes = identity.inputStream().use { bounded(it, FoxOwnedEnrollmentFrames.MAX_IDENTITY_BYTES) } ?: return false
        try { FoxOwnedEnrollmentIdentity.valid(bytes) } finally { bytes.fill(0) }
    }.getOrDefault(false)

    internal fun groupedAuthorities(locations: JSONArray): Map<String, Set<String>> {
        if (locations.length() !in 1..MAX_ROWS) return emptyMap()
        val result = mutableMapOf<String, MutableSet<String>>()
        repeat(locations.length()) { index ->
            val item = locations.optJSONObject(index) ?: return@repeat
            val country = item.opt("country_code") as? String ?: return@repeat
            if (!countryPattern.matches(country)) return@repeat
            val host = item.opt("host") as? String ?: return@repeat
            val port = item.opt("port") as? Int ?: return@repeat
            val authority = "$host:$port"
            if (validAuthority(authority)) result.getOrPut(country) { mutableSetOf() }.add(authority)
        }
        return result
    }

    internal fun cachedAuthorities(record: ByteArray, country: String, wall: Long, elapsed: Long): Set<String> =
        runCatching {
            if (record.size !in 1..MAX_CACHE || !countryPattern.matches(country)) return emptySet()
            val json = JSONObject(String(record, Charsets.UTF_8))
            val createdWall = json.opt("wall") as? Number ?: return emptySet()
            val createdElapsed = json.opt("elapsed") as? Number ?: return emptySet()
            if (createdWall !is Int && createdWall !is Long || createdElapsed !is Int && createdElapsed !is Long) return emptySet()
            val w = createdWall.toLong()
            val e = createdElapsed.toLong()
            if (w <= 0 || e < 0 || wall < w || elapsed < e || wall - w > TTL_MS || elapsed - e > TTL_MS) return emptySet()
            val names = json.optJSONObject("locations")?.optJSONArray(country) ?: return emptySet()
            if (names.length() !in 1..MAX_ROWS) return emptySet()
            buildSet {
                repeat(names.length()) { index ->
                    val authority = names.opt(index) as? String ?: return emptySet()
                    if (!validAuthority(authority)) return emptySet()
                    add(authority)
                }
            }
        }.getOrDefault(emptySet())

    private fun validAuthority(authority: String): Boolean {
        val host = authority.substringBeforeLast(':', "")
        val port = authority.substringAfterLast(':', "")
        return (port == "443" || port == "2499") && host.length in 3..253 && '.' in host &&
            host.any { it in 'a'..'z' } && host.split('.').all(labelPattern::matches)
    }

    private fun read(context: Context, name: String, limit: Int): ByteArray? = runCatching {
        AtomicFile(File(context.noBackupFilesDir, name)).openRead().use { bounded(it, limit) }
    }.getOrNull()

    private fun write(context: Context, name: String, value: ByteArray): Boolean = runCatching {
        val file = AtomicFile(File(context.noBackupFilesDir, name))
        val output = file.startWrite()
        try {
            output.write(value)
            file.finishWrite(output)
            true
        } catch (_: Exception) {
            file.failWrite(output)
            false
        }
    }.getOrDefault(false)

    private fun bounded(input: InputStream, limit: Int): ByteArray? {
        val buffer = ByteArray(limit + 1)
        var used = 0
        try {
            while (used < buffer.size) {
                val count = input.read(buffer, used, buffer.size - used)
                if (count < 0) return buffer.copyOf(used)
                if (count == 0) return null
                used += count
            }
            return null
        } finally { buffer.fill(0) }
    }
}
