package com.v2ray.ang.util

import android.content.Context
import android.os.Build
import com.v2ray.ang.BuildConfig
import java.io.File
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/** App-private, bounded diagnostics. Never includes account vaults or configuration files. */
object DiagnosticArchive {
    @Volatile private var directory: File? = null
    private val lock = Any()
    fun initialize(context: Context) {
        directory = File(context.filesDir, "diagnostics").apply { mkdirs() }
        append("SESSION_START id=${java.util.UUID.randomUUID().toString().take(8)} version=${BuildConfig.VERSION_NAME} code=${BuildConfig.VERSION_CODE} sdk=${Build.VERSION.SDK_INT} abi=${Build.SUPPORTED_ABIS.firstOrNull()}")
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, error ->
            append("FATAL ${thread.name}: ${error.stackTraceToString()}")
            previous?.uncaughtException(thread, error)
        }
    }
    fun redact(text: String): String = DiagnosticSensitiveFields.redact(text)
        .replace(Regex("""(?i)(\x22(?:access_token|refresh_token|session_token|sessionToken|authPW|password|token|authorization|private_key|privateKey|secret)\x22\s*:\s*)\x22(?:\\.|[^\x22\\])*\x22"""), "$1\"[redacted]\"")
        .replace(Regex("(?i)(Bearer\\s+)[^\\s\"']+"), "$1[redacted]")
        .replace(Regex("(?i)(\"?(?:access_token|refresh_token|session_token|sessionToken|authPW|password|token|authorization|private_key|privateKey|secret)\"?\\s*[:=]\\s*\"?)[^\"\\s,}]+"), "$1[redacted]")
        .replace(Regex("[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\\.[a-zA-Z]{2,}"), "[email]")
        .replace(Regex("(?i)(?:vless|vmess|trojan|ss|socks5?)://[^\\s\"']+"), "[profile link]")
        .replace(Regex("(?i)\\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\\b"), "[id]")
    fun append(message: String) {
        val dir = directory ?: return
        runCatching { synchronized(lock) {
            val file = File(dir, "application.log")
            if (file.length() > 1024 * 1024) {
                File(dir, "previous.log").delete()
                file.renameTo(File(dir, "previous.log"))
            }
            file.appendText("${java.time.Instant.now()} ${redact(message).take(16384)}\n")
        } }
    }
    private const val CONNECTION_TRACE = "connection.events"
    private const val CONNECTION_TRACE_BYTES = 64 * 1024L
    private const val CONNECTION_TRACE_RECORDS = 300

    internal fun recordConnection(
        event: ConnectionDiagnosticEvent,
        route: DiagnosticEntryRoute,
        durationMillis: Long? = null,
    ) {
        val dir = directory ?: return
        val line = ConnectionDiagnosticRecord.format(android.os.SystemClock.elapsedRealtime(), event, route, durationMillis)
        runCatching { synchronized(lock) {
            val trace = File(dir, CONNECTION_TRACE)
            if (trace.length() + line.length + 1 > CONNECTION_TRACE_BYTES) {
                val retained = trace.useLines {
                    ConnectionDiagnosticRecord.retainedRecords(it, CONNECTION_TRACE_RECORDS)
                }
                trace.writeText(retained.joinToString("\n", postfix = "\n"))
            }
            trace.appendText(line + "\n")
        } }
    }

    /** A user-initiated export of allowlisted fields only, never raw logcat. */
    fun createConnectionReport(context: Context): File {
        val dir = File(context.cacheDir, "shared_logs").apply { mkdirs() }
        dir.listFiles()?.filter { System.currentTimeMillis() - it.lastModified() > 86400000 }?.forEach { it.delete() }
        val stamp = java.time.ZonedDateTime.now().format(java.time.format.DateTimeFormatter.ofPattern("yyyyMMdd-HHmmss-SSS"))
        val file = File(dir, "DicodePing-connection-report-$stamp.zip")
        val trace = directory?.let { File(it, CONNECTION_TRACE) }
        val records = runCatching {
            if (trace?.isFile == true && trace.length() <= CONNECTION_TRACE_BYTES) {
                trace.useLines { ConnectionDiagnosticRecord.retainedRecords(it, CONNECTION_TRACE_RECORDS) }
            } else emptyList()
        }.getOrDefault(emptyList())
        ZipOutputStream(file.outputStream()).use { zip ->
            fun entry(name: String, content: String) {
                zip.putNextEntry(ZipEntry(name)); zip.write(content.toByteArray()); zip.closeEntry()
            }
            entry("summary.txt", "schema=1\napp_version=${BuildConfig.VERSION_NAME}\nandroid_sdk=${Build.VERSION.SDK_INT}\n" +
                "exported_utc=${java.time.Instant.now()}\nexport_elapsed_since_boot_ms=${android.os.SystemClock.elapsedRealtime()}\n" +
                appVisibleNetwork(context))
            entry("connection-events.txt", records.joinToString("\n"))
            entry("README.txt", "READY is the state reported to the app, not an end-to-end traffic check. " +
                "A READY duration, when present, measures preparation of the owned core, not total connection time or site speed. " +
                "Manual delay events report only the existing manual connection check; they do not measure site speed or break down DNS/TLS. " +
                "The Android network snapshot is app-visible and may show the underlying link instead of the tunnel. " +
                "Elapsed timestamps reset on reboot. This report excludes raw logs, addresses, URLs and account data.")
        }
        return file
    }

    private fun appVisibleNetwork(context: Context): String {
        val manager = context.getSystemService(android.net.ConnectivityManager::class.java)
            ?: return "app_visible_network=unavailable\n"
        return try {
            val network = manager.activeNetwork ?: return "app_visible_network=none\n"
            val caps = manager.getNetworkCapabilities(network) ?: return "app_visible_network=unknown\n"
            val transport = when {
                caps.hasTransport(android.net.NetworkCapabilities.TRANSPORT_VPN) -> "vpn_visible"
                caps.hasTransport(android.net.NetworkCapabilities.TRANSPORT_WIFI) -> "wifi"
                caps.hasTransport(android.net.NetworkCapabilities.TRANSPORT_CELLULAR) -> "cellular"
                caps.hasTransport(android.net.NetworkCapabilities.TRANSPORT_ETHERNET) -> "ethernet"
                else -> "other"
            }
            "app_visible_network=$transport\nandroid_validated=" +
                "${caps.hasCapability(android.net.NetworkCapabilities.NET_CAPABILITY_VALIDATED)}\n"
        } catch (_: SecurityException) {
            "app_visible_network=unavailable\n"
        }
    }
}
