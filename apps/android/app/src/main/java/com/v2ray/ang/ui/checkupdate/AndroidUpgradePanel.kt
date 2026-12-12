package com.v2ray.ang.ui.checkupdate

import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.os.Build
import android.os.Environment
import android.os.ParcelFileDescriptor
import android.provider.Settings
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import androidx.core.content.pm.PackageInfoCompat
import androidx.core.net.toUri
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.v2ray.ang.AppConfig
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.R
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.handler.ReleaseCompatibility
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.SettingsMenuItem
import java.io.File
import java.io.IOException
import java.net.InetSocketAddress
import java.net.Proxy
import java.security.MessageDigest
import java.util.UUID
import java.util.concurrent.TimeUnit
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.Credentials
import okhttp3.OkHttpClient
import okhttp3.Request

private const val ApkMime = "application/vnd.android.package-archive"
private const val MaxApkBytes = 768L * 1024 * 1024

internal data class AndroidUpgradeRequest(val url: String, val version: String)
internal enum class AndroidUpgradeStep {
    IDLE,
    DOWNLOADING,
    VERIFYING,
    READY_TO_INSTALL,
    PERMISSION_REQUIRED,
    INSTALLER_OPENED,
    FAILED,
}
private data class UpgradeTransfer(val id: Long, val request: AndroidUpgradeRequest)
private data class UpgradeProgress(val status: Int = 0, val fraction: Float? = null)
private enum class OpenOutcome { Permission, Installer, Rejected }

internal fun supportsDirectUpgrade(packageName: String): Boolean =
    packageName == "ir.dicode.ping.fdroid" || packageName == "ir.dicode.ping.tv"

@Composable
internal fun AndroidUpgradePanel(
    request: AndroidUpgradeRequest?,
    onStepChanged: (AndroidUpgradeStep) -> Unit = {},
) {
    val context = LocalContext.current
    val resources = LocalResources.current
    if (!supportsDirectUpgrade(context.packageName)) return
    val downloadManager = context.getSystemService(DownloadManager::class.java) ?: return
    val preferences = remember(context) { context.getSharedPreferences("app-upgrade-download", Context.MODE_PRIVATE) }
    var transfer by remember {
        val id = preferences.getLong("id", -1)
        val version = preferences.getString("version", null)
        val url = preferences.getString("url", null)
        mutableStateOf(
            if (id >= 0 && version != null && url != null &&
                AndroidUpgradePolicy.officialAsset(url, version, BuildConfig.TV_BUILD) &&
                ReleaseCompatibility.compareVersions(version, BuildConfig.VERSION_NAME) > 0
            ) UpgradeTransfer(id, AndroidUpgradeRequest(url, version)) else null
        )
    }
    var progress by remember(transfer?.id) { mutableStateOf(UpgradeProgress()) }
    var fallbackApk by remember(transfer?.id) { mutableStateOf<File?>(null) }
    var fallbackRunning by remember(transfer?.id) { mutableStateOf(false) }
    var opening by remember { mutableStateOf(false) }
    var rejected by remember(transfer?.id) { mutableStateOf(false) }
    var permissionPending by remember(transfer?.id) { mutableStateOf(false) }
    var installerOpened by remember(transfer?.id) { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val lifecycleOwner = LocalLifecycleOwner.current

    fun launchInstaller(currentTransfer: UpgradeTransfer, stagedFallback: File?) {
        if (opening) return
        opening = true
        scope.launch {
            try {
                when (openVerifiedUpgrade(context, downloadManager, currentTransfer, stagedFallback)) {
                    OpenOutcome.Rejected -> rejected = true
                    OpenOutcome.Permission -> permissionPending = true
                    OpenOutcome.Installer -> {
                        permissionPending = false
                        installerOpened = true
                    }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (_: RuntimeException) {
                context.toastError(R.string.dicode_upgrade_installer_failed)
            } finally {
                opening = false
            }
        }
    }

    fun startOkHttpFallback(target: UpgradeTransfer) {
        if (fallbackRunning) return
        fallbackRunning = true
        progress = UpgradeProgress(DownloadManager.STATUS_RUNNING, 0f)
        scope.launch {
            try {
                val downloaded = withContext(Dispatchers.IO) {
                    downloadUpgradeWithProxyFallback(context, target) { fraction ->
                        progress = UpgradeProgress(DownloadManager.STATUS_RUNNING, fraction)
                    }
                }
                if (downloaded != null) {
                    fallbackApk = downloaded
                    progress = UpgradeProgress(DownloadManager.STATUS_SUCCESSFUL, 1f)
                } else {
                    progress = UpgradeProgress(DownloadManager.STATUS_FAILED, null)
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } catch (_: Exception) {
                progress = UpgradeProgress(DownloadManager.STATUS_FAILED, null)
            } finally {
                fallbackRunning = false
            }
        }
    }

    fun queue(next: AndroidUpgradeRequest) {
        if (!AndroidUpgradePolicy.officialAsset(next.url, next.version, BuildConfig.TV_BUILD)) {
            context.toastError(R.string.dicode_upgrade_rejected)
            return
        }
        fallbackApk?.delete()
        fallbackApk = null
        try {
            val fileName = "update-${UUID.randomUUID()}.apk"
            val id = downloadManager.enqueue(DownloadManager.Request(next.url.toUri())
                .setTitle(resources.getString(R.string.dicode_upgrade_for_version, next.version))
                .setMimeType(ApkMime)
                .setDestinationInExternalFilesDir(context, Environment.DIRECTORY_DOWNLOADS, fileName)
                .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE))
            transfer?.let { if (it.id >= 0) runCatching { downloadManager.remove(it.id) } }
            preferences.edit().putLong("id", id).putString("version", next.version).putString("url", next.url).apply()
            transfer = UpgradeTransfer(id, next)
        } catch (_: RuntimeException) {
            val fallbackId = System.currentTimeMillis()
            val fallbackTransfer = UpgradeTransfer(fallbackId, next)
            transfer = fallbackTransfer
            startOkHttpFallback(fallbackTransfer)
        }
    }

    LaunchedEffect(request) {
        if (request != null && request != transfer?.request && !opening) queue(request)
    }
    LaunchedEffect(transfer?.id) {
        val current = transfer ?: return@LaunchedEffect
        if (fallbackApk != null || fallbackRunning) return@LaunchedEffect
        var dmResult: UpgradeProgress
        while (true) {
            dmResult = withContext(Dispatchers.IO) {
                try {
                    downloadManager.query(DownloadManager.Query().setFilterById(current.id))?.use { cursor ->
                        if (!cursor.moveToFirst()) return@use null
                        val status = cursor.getInt(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
                        val total = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
                        val soFar = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
                        UpgradeProgress(status, if (total > 0) (soFar.toDouble() / total).toFloat().coerceIn(0f, 1f) else null)
                    } ?: UpgradeProgress(DownloadManager.STATUS_FAILED)
                } catch (_: RuntimeException) {
                    UpgradeProgress(DownloadManager.STATUS_FAILED)
                }
            }
            if (dmResult.status == DownloadManager.STATUS_FAILED) {
                startOkHttpFallback(current)
                break
            }
            progress = dmResult
            if (dmResult.status == DownloadManager.STATUS_SUCCESSFUL) break
            delay(700)
        }
    }

    val current = transfer
    if (current == null) {
        LaunchedEffect(Unit) { onStepChanged(AndroidUpgradeStep.IDLE) }
        return
    }
    val failed = (progress.status == DownloadManager.STATUS_FAILED && !fallbackRunning) || rejected
    val ready = progress.status == DownloadManager.STATUS_SUCCESSFUL && !failed
    val downloading = !ready && !failed

    DisposableEffect(lifecycleOwner, current.id, permissionPending, ready, opening, installerOpened, fallbackApk) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME &&
                permissionPending &&
                ready &&
                !opening &&
                !installerOpened &&
                (Build.VERSION.SDK_INT < Build.VERSION_CODES.O || context.packageManager.canRequestPackageInstalls())
            ) {
                launchInstaller(current, fallbackApk)
            }
        }
        lifecycleOwner.lifecycle.addObserver(observer)
        onDispose { lifecycleOwner.lifecycle.removeObserver(observer) }
    }
    LaunchedEffect(failed, ready, opening, permissionPending, installerOpened) {
        val nextStep = when {
            failed -> AndroidUpgradeStep.FAILED
            opening -> AndroidUpgradeStep.VERIFYING
            installerOpened -> AndroidUpgradeStep.INSTALLER_OPENED
            permissionPending -> AndroidUpgradeStep.PERMISSION_REQUIRED
            ready -> AndroidUpgradeStep.READY_TO_INSTALL
            else -> AndroidUpgradeStep.DOWNLOADING
        }
        onStepChanged(nextStep)
    }
    Column(Modifier.fillMaxWidth()) {
        SettingsMenuItem(
            title = stringResource(when {
                opening -> R.string.dicode_upgrade_checking_package
                ready -> R.string.dicode_optional_open_installer
                failed -> R.string.dicode_upgrade_retry
                else -> R.string.dicode_upgrade_downloading
            }),
            subtitle = when {
                rejected -> stringResource(R.string.dicode_upgrade_rejected)
                failed -> stringResource(R.string.dicode_upgrade_download_failed)
                permissionPending -> stringResource(R.string.dicode_upgrade_step_permission)
                ready -> stringResource(R.string.dicode_upgrade_step_installer)
                else -> stringResource(R.string.dicode_upgrade_for_version, current.request.version)
            },
            enabled = !opening && !downloading,
            onClick = {
                if (failed) {
                    rejected = false
                    permissionPending = false
                    installerOpened = false
                    queue(current.request)
                } else if (ready && !opening) {
                    launchInstaller(current, fallbackApk)
                }
            },
        )
        if (downloading) {
            val modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 6.dp)
            val fraction = progress.fraction
            if (fraction == null) AppLoadingPlaceholder(modifier)
            else LinearProgressIndicator(progress = { fraction }, modifier = modifier)
        }
    }
}

private suspend fun openVerifiedUpgrade(
    context: Context,
    manager: DownloadManager,
    transfer: UpgradeTransfer,
    fallbackApk: File?,
): OpenOutcome {
    val pm = context.packageManager
    // Allowing this app to request installation is a separate, explicit Android
    // setting. We never install automatically or bypass the confirmation screen.
    val file = withContext(Dispatchers.IO) {
        if (fallbackApk != null && fallbackApk.isFile) {
            verifyArchiveFile(context, fallbackApk, transfer)
        } else {
            stageVerifiedArchive(context, manager, transfer)
        }
    } ?: return OpenOutcome.Rejected
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !pm.canRequestPackageInstalls()) {
        context.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, "package:${context.packageName}".toUri()))
        return OpenOutcome.Permission
    }
    val uri = FileProvider.getUriForFile(context, "${context.packageName}.cache", file)
    val install = Intent(Intent.ACTION_VIEW).setDataAndType(uri, ApkMime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
    context.startActivity(install)
    return OpenOutcome.Installer
}

private suspend fun downloadUpgradeWithProxyFallback(
    context: Context,
    transfer: UpgradeTransfer,
    onProgress: (Float?) -> Unit,
): File? {
    val directory = File(context.cacheDir, "verified-app-upgrades")
    if (!directory.exists() && !directory.mkdirs()) return null
    val staged = File(directory, "upgrade-okhttp-${transfer.id}.apk")
    val attempts = buildList {
        add(null)
        val httpPort = SettingsManager.getHttpPort()
        if (httpPort > 0) add(Proxy(Proxy.Type.HTTP, InetSocketAddress(AppConfig.LOOPBACK, httpPort)))
        val socksPort = SettingsManager.getSocksPort()
        if (socksPort > 0) add(Proxy(Proxy.Type.SOCKS, InetSocketAddress(AppConfig.LOOPBACK, socksPort)))
    }
    for (proxy in attempts) {
        if (staged.exists()) staged.delete()
        val ok = streamUpgradeApk(transfer.request.url, staged, proxy, onProgress)
        if (ok) {
            val verified = verifyArchiveFile(context, staged, transfer)
            if (verified != null) return verified
        }
    }
    staged.delete()
    return null
}

private suspend fun streamUpgradeApk(
    url: String,
    target: File,
    proxy: Proxy?,
    onProgress: (Float?) -> Unit,
): Boolean {
    val coroutine = kotlinx.coroutines.currentCoroutineContext()
    val builder = OkHttpClient.Builder()
        .connectTimeout(15_000, TimeUnit.MILLISECONDS)
        .readTimeout(45_000, TimeUnit.MILLISECONDS)
        .followRedirects(true)
        .followSslRedirects(true)
    if (proxy != null) {
        builder.proxy(proxy)
        val user = SettingsManager.getSocksUsername()
        val pass = SettingsManager.getSocksPassword()
        if (proxy.type() == Proxy.Type.HTTP && !user.isNullOrBlank() && !pass.isNullOrBlank()) {
            builder.proxyAuthenticator { _, response ->
                if (response.request.header("Proxy-Authorization") != null) null
                else response.request.newBuilder()
                    .header("Proxy-Authorization", Credentials.basic(user, pass))
                    .build()
            }
        }
    }
    val request = Request.Builder()
        .url(url)
        .get()
        .header("User-Agent", "DicodePing/${BuildConfig.VERSION_NAME}")
        .header("Accept-Encoding", "identity")
        .build()
    return try {
        builder.build().newCall(request).execute().use { response ->
            if (!response.isSuccessful) return false
            val body = response.body
            val total = body.contentLength()
            if (total > MaxApkBytes) return false
            val digest = MessageDigest.getInstance("SHA-256")
            var copied = 0L
            var lastPct = -1
            val buf = ByteArray(64 * 1024)
            body.byteStream().use { input ->
                target.outputStream().use { output ->
                    while (true) {
                        coroutine.ensureActive()
                        val n = input.read(buf)
                        if (n < 0) break
                        if (n == 0) continue
                        copied += n
                        if (copied > MaxApkBytes) throw IOException("Update package too large")
                        digest.update(buf, 0, n)
                        output.write(buf, 0, n)
                        if (total > 0L) {
                            val pct = ((copied * 100L) / total).toInt().coerceIn(0, 100)
                            if (pct != lastPct) {
                                lastPct = pct
                                withContext(Dispatchers.Main.immediate) { onProgress(pct / 100f) }
                            }
                        }
                    }
                }
            }
            copied > 0L && digest.digest().size == 32
        }
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (_: Exception) {
        false
    }
}

@Suppress("DEPRECATION")
private fun verifyArchiveFile(context: Context, file: File, transfer: UpgradeTransfer): File? {
    val pm = context.packageManager
    var verified = false
    return try {
        if (!file.isFile || file.length() !in 1..MaxApkBytes) return null
        val signingFlags = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            PackageManager.GET_SIGNING_CERTIFICATES
        } else {
            PackageManager.GET_SIGNATURES
        }
        val installed = pm.getPackageInfo(context.packageName, signingFlags)
        val archive = pm.getPackageArchiveInfo(file.absolutePath, signingFlags) ?: return null
        verified = AndroidUpgradePolicy.compatible(
            context.packageName, archive.packageName,
            PackageInfoCompat.getLongVersionCode(installed), PackageInfoCompat.getLongVersionCode(archive),
            transfer.request.version, archive.versionName, installed.signerDigests(), archive.signerDigests()
        )
        if (verified) file else null
    } catch (_: PackageManager.NameNotFoundException) {
        null
    } catch (_: RuntimeException) {
        null
    } finally {
        if (!verified) file.delete()
    }
}

@Suppress("DEPRECATION")
private fun stageVerifiedArchive(context: Context, manager: DownloadManager, transfer: UpgradeTransfer): File? {
    val directory = File(context.cacheDir, "verified-app-upgrades")
    if (!directory.exists() && !directory.mkdirs()) return null
    val file = File(directory, "upgrade-${transfer.id}.apk")
    return try {
        ParcelFileDescriptor.AutoCloseInputStream(manager.openDownloadedFile(transfer.id)).use { input ->
            file.outputStream().use { output ->
                val buffer = ByteArray(64 * 1024)
                var size = 0L
                val digest = MessageDigest.getInstance("SHA-256")
                while (true) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    size += count
                    if (size > MaxApkBytes) throw IOException("Update package too large")
                    digest.update(buffer, 0, count)
                    output.write(buffer, 0, count)
                }
            }
        }
        verifyArchiveFile(context, file, transfer)
    } catch (_: IOException) {
        file.delete()
        null
    } catch (_: RuntimeException) {
        file.delete()
        null
    }
}

@Suppress("DEPRECATION")
private fun PackageInfo.signerDigests(): Set<String> {
    val signers = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
        signingInfo?.apkContentsSigners.orEmpty()
    } else {
        signatures.orEmpty()
    }
    return signers.map { signature ->
        MessageDigest.getInstance("SHA-256").digest(signature.toByteArray()).joinToString("") { "%02x".format(it) }
    }.toSet()
}
