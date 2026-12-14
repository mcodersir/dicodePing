package com.v2ray.ang.ui.settings

import android.app.Activity
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ApplicationInfo
import android.content.pm.PackageInstaller
import android.os.Build
import androidx.core.content.ContextCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.handler.SettingsManager
import java.io.File
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URI
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap
import javax.net.ssl.HttpsURLConnection
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

internal enum class OptionalCoreInstallOutcome { INSTALLED, DECLINED, FAILED }

internal class OptionalCoreInstallReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val action = intent.action ?: return
        channels[action]?.trySend(intent)
    }

    companion object {
        private val channels = ConcurrentHashMap<String, Channel<Intent>>()

        fun register(action: String, channel: Channel<Intent>) {
            channels[action] = channel
        }

        fun unregister(action: String) {
            channels.remove(action)
        }
    }
}

internal object OptionalCoreSplitDelivery {
    private const val REPO_ORIGIN = "https://github.com/mcodersir/dicodePing/releases/download/"
    private val redirectHosts = setOf(
        "release-assets.githubusercontent.com",
        "objects.githubusercontent.com",
        "github-releases.githubusercontent.com",
        "media.githubusercontent.com",
    )

    suspend fun download(context: Context, artifact: OptionalSplitArtifact,
                         onProgress: (Float) -> Unit): File? {
        var staged: File? = null
        var delivered = false
        try {
            val result = withContext(Dispatchers.IO) { downloadFile(context, artifact, onProgress) { staged = it } }
            delivered = result != null
            return result
        } finally {
            // withContext can deliver cancellation instead of its successful
            // result; the caller must not have to clean up that orphaned file.
            if (!delivered) staged?.delete()
        }
    }

    private suspend fun downloadFile(context: Context, artifact: OptionalSplitArtifact,
                                     onProgress: (Float) -> Unit, setFile: (File) -> Unit): File? {
        val scope = kotlinx.coroutines.currentCoroutineContext()
        try {
            val root = File(context.cacheDir.canonicalFile, "optional-core-splits").apply { mkdirs() }
            if (!root.isDirectory || root.canonicalFile != root.absoluteFile) return null
            val file = File.createTempFile("verified-", ".apk", root).also(setFile)
            val pin = artifact.pin
            val url = URI(REPO_ORIGIN + artifact.releaseTag + "/" + artifact.asset)
            val conn = openApprovedWithProxyFallback(url) { scope.ensureActive() }
            try {
                val declared = conn.contentLengthLong
                if (declared != -1L && declared != pin.bytes) return null
                val hash = MessageDigest.getInstance("SHA-256")
                var copied = 0L
                var lastPercentage = -1
                val deadline = android.os.SystemClock.elapsedRealtime() + 180_000
                conn.inputStream.use { input ->
                    file.outputStream().use { output ->
                        val scratch = ByteArray(64 * 1024)
                        while (true) {
                            scope.ensureActive()
                            if (android.os.SystemClock.elapsedRealtime() >= deadline) throw IOException("Download timed out")
                            val n = input.read(scratch)
                            if (n < 0) break
                            if (n == 0 || copied + n > pin.bytes) throw IOException("Invalid download")
                            copied += n
                            hash.update(scratch, 0, n)
                            output.write(scratch, 0, n)
                            val percentage = (100 * copied / pin.bytes).toInt()
                            if (percentage != lastPercentage) {
                                lastPercentage = percentage
                                withContext(Dispatchers.Main.immediate) { onProgress(percentage / 100f) }
                            }
                        }
                    }
                }
                // Do no external execution; exact bytes are again reverified while
                // copying into PackageInstaller.
                return if (copied == pin.bytes && MessageDigest.isEqual(hash.digest(), pin.sha256)) file else null
            } finally { conn.disconnect() }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (_: IOException) {
            return null
        } catch (_: SecurityException) {
            return null
        }
    }

    private fun openApprovedWithProxyFallback(initial: URI, checkActive: () -> Unit): HttpsURLConnection {
        try {
            return openApproved(initial, proxy = null, checkActive = checkActive)
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (directError: IOException) {
            val httpPort = SettingsManager.getHttpPort()
            if (httpPort > 0) {
                val proxy = Proxy(Proxy.Type.HTTP, InetSocketAddress(AppConfig.LOOPBACK, httpPort))
                return openApproved(initial, proxy = proxy, checkActive = checkActive)
            }
            val socksPort = SettingsManager.getSocksPort()
            if (socksPort > 0) {
                val proxy = Proxy(Proxy.Type.SOCKS, InetSocketAddress(AppConfig.LOOPBACK, socksPort))
                return openApproved(initial, proxy = proxy, checkActive = checkActive)
            }
            throw directError
        }
    }

    private fun openApproved(initial: URI, proxy: Proxy? = null, checkActive: () -> Unit): HttpsURLConnection {
        var current = initial
        val proxyUser = SettingsManager.getSocksUsername()
        val proxyPass = SettingsManager.getSocksPassword()
        val proxyAuthHeader = if (proxy?.type() == Proxy.Type.HTTP && !proxyUser.isNullOrBlank() && !proxyPass.isNullOrBlank()) {
            "Basic " + android.util.Base64.encodeToString(
                "$proxyUser:$proxyPass".toByteArray(Charsets.UTF_8),
                android.util.Base64.NO_WRAP,
            )
        } else {
            null
        }
        for (hop in 0..3) {
            checkActive()
            if (!permitted(current, hop == 0)) throw IOException("Unapproved download origin")
            val connection = if (proxy != null) current.toURL().openConnection(proxy) else current.toURL().openConnection()
            val conn = (connection as HttpsURLConnection).apply {
                instanceFollowRedirects = false
                connectTimeout = 12_000
                readTimeout = 8_000
                setRequestProperty("Accept-Encoding", "identity")
                if (proxyAuthHeader != null) setRequestProperty("Proxy-Authorization", proxyAuthHeader)
            }
            try {
                when (conn.responseCode) {
                    200 -> return conn
                    301, 302, 307, 308 -> {
                        val target = conn.getHeaderField("Location") ?: throw IOException("Invalid redirect")
                        current = current.resolve(target)
                    }
                    else -> throw IOException("Optional split unavailable")
                }
            } catch (error: Exception) {
                conn.disconnect()
                throw error
            }
            conn.disconnect()
        }
        throw IOException("Too many redirects")
    }

    internal fun permitted(uri: URI, initial: Boolean): Boolean {
        if (uri.scheme != "https" || uri.userInfo != null || uri.fragment != null ||
            uri.port !in setOf(-1, 443)) return false
        if (!initial) return uri.host in redirectHosts &&
            uri.rawPath?.isNotEmpty() == true && !uri.rawPath.contains("..")
        return uri.host == "github.com" && uri.rawQuery == null &&
            uri.rawPath?.startsWith("/mcodersir/dicodePing/releases/download/") == true &&
            !uri.rawPath.contains("..") && !uri.rawPath.contains('%')
    }

    suspend fun install(activity: Activity, artifact: OptionalSplitArtifact, file: File,
                        mayPrompt: () -> Boolean): OptionalCoreInstallOutcome {
        val app = activity.applicationContext
        val nonce = UUID.randomUUID().toString()
        val action = app.packageName + ".OPTIONAL_CORE_RESULT." + nonce
        // Explicit BroadcastReceiver component satisfies Android explicit-PendingIntent hardening
        // while keeping FLAG_MUTABLE on API 31+ so PackageInstaller can fill status extras.
        val callbackIntent = Intent(app, OptionalCoreInstallReceiver::class.java).setAction(action)
        val mutableFlag = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) PendingIntent.FLAG_MUTABLE else 0
        val pending = PendingIntent.getBroadcast(app, 0, callbackIntent,
            PendingIntent.FLAG_CANCEL_CURRENT or mutableFlag)
        val results = Channel<Intent>(capacity = 8)
        OptionalCoreInstallReceiver.register(action, results)
        var sessionId: Int? = null
        var finished = false
        try {
            val outcome = withTimeoutOrNull(120_000L) installFlow@ {
                val id = OptionalCoreSplitInstaller.submitApprovedSplit(app, artifact.pin, file::inputStream,
                    mayPrompt, pending.intentSender) ?: return@installFlow OptionalCoreInstallOutcome.FAILED
                sessionId = id
                var prompted = false
                while (true) {
                    val result = results.receive()
                    if (result.getIntExtra(PackageInstaller.EXTRA_SESSION_ID, -1) != id) continue
                    val name = result.getStringExtra(PackageInstaller.EXTRA_PACKAGE_NAME)
                    if (name != null && name != app.packageName) continue
                    when (result.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)) {
                        PackageInstaller.STATUS_PENDING_USER_ACTION -> {
                            if (prompted || !mayPrompt() || activity.isFinishing || activity.isDestroyed)
                                return@installFlow OptionalCoreInstallOutcome.FAILED
                            val installer = confirmation(result) ?: return@installFlow OptionalCoreInstallOutcome.FAILED
                            val target = installer.resolveActivity(app.packageManager)
                                ?: return@installFlow OptionalCoreInstallOutcome.FAILED
                            val info = app.packageManager.getActivityInfo(target, 0).applicationInfo
                            if (info.flags and (ApplicationInfo.FLAG_SYSTEM or ApplicationInfo.FLAG_UPDATED_SYSTEM_APP) == 0)
                                return@installFlow OptionalCoreInstallOutcome.FAILED
                            activity.startActivity(installer.setComponent(target))
                            prompted = true
                        }
                        PackageInstaller.STATUS_SUCCESS -> {
                            finished = true
                            val verified = withContext(Dispatchers.IO) { OptionalCoreSplitCatalogReader.choose(app) }
                            return@installFlow if (verified.offer == OptionalCoreOffer.INSTALLED)
                                OptionalCoreInstallOutcome.INSTALLED else OptionalCoreInstallOutcome.FAILED
                        }
                        PackageInstaller.STATUS_FAILURE_ABORTED -> {
                            finished = true
                            return@installFlow OptionalCoreInstallOutcome.DECLINED
                        }
                        else -> {
                            finished = true
                            return@installFlow OptionalCoreInstallOutcome.FAILED
                        }
                    }
                }
                @Suppress("UNREACHABLE_CODE")
                OptionalCoreInstallOutcome.FAILED
            }
            return outcome ?: OptionalCoreInstallOutcome.FAILED
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (_: Exception) {
            return OptionalCoreInstallOutcome.FAILED
        } finally {
            OptionalCoreInstallReceiver.unregister(action)
            pending.cancel()
            results.close()
            if (!finished) sessionId?.let { runCatching { app.packageManager.packageInstaller.abandonSession(it) } }
        }
    }

    @Suppress("DEPRECATION")
    private fun confirmation(result: Intent): Intent? =
        if (Build.VERSION.SDK_INT >= 33) result.getParcelableExtra(Intent.EXTRA_INTENT, Intent::class.java)
        else result.getParcelableExtra(Intent.EXTRA_INTENT)
}
