package com.v2ray.ang.ui.settings

import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Environment
import android.provider.Settings
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.net.toUri
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.R
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.SettingsMenuItem
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import java.io.File
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext

private const val DownloadMime = "application/vnd.android.package-archive"
private data class DownloadState(val status: Int = 0, val fraction: Float? = null)

@Composable
internal fun OptionalAndroidCores(showInstalledPackage: Boolean = false) {
    val context = LocalContext.current
    val nativeDir = context.applicationInfo.nativeLibraryDir
    if (context.packageName != "ir.dicode.ping.fdroid" || !File(nativeDir, "libdicodefox.so").exists()) return
    if (File(nativeDir, "libsingbox.so").exists()) {
        if (showInstalledPackage) {
            Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp)) {
                Text(
                    text = stringResource(R.string.optional_cores_android),
                    style = MaterialTheme.typography.titleMedium,
                    modifier = Modifier.semantics { heading() },
                )
                Text(
                    text = stringResource(R.string.dicode_optional_full_installed),
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    style = MaterialTheme.typography.bodyMedium,
                    modifier = Modifier.padding(top = 5.dp),
                )
            }
        }
        return
    }
    val downloadManager = context.getSystemService(DownloadManager::class.java) ?: return
    val version = BuildConfig.VERSION_NAME
    if (!Regex("""\d+\.\d+\.\d+""").matches(version)) return

    val preferences = remember(context, version) { context.getSharedPreferences("core-package-download-$version", Context.MODE_PRIVATE) }
    var downloadId by rememberSaveable { mutableLongStateOf(preferences.getLong("id", -1L)) }
    var download by remember(downloadId) { mutableStateOf(DownloadState()) }
    LaunchedEffect(downloadId) {
        if (downloadId < 0) return@LaunchedEffect
        while (true) {
            download = withContext(Dispatchers.IO) {
                downloadManager.query(DownloadManager.Query().setFilterById(downloadId))?.use { cursor ->
                    if (!cursor.moveToFirst()) return@use null
                    val status = cursor.getInt(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
                    val total = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
                    val received = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
                    DownloadState(status, if (total > 0) (received.toDouble() / total).toFloat().coerceIn(0f, 1f) else null)
                } ?: DownloadState(DownloadManager.STATUS_FAILED)
            }
            if (download.status in listOf(DownloadManager.STATUS_FAILED, DownloadManager.STATUS_SUCCESSFUL)) break
            delay(750)
        }
    }

    val ready = download.status == DownloadManager.STATUS_SUCCESSFUL
    val downloading = downloadId >= 0 && !ready && download.status != DownloadManager.STATUS_FAILED
    val title = stringResource(R.string.optional_cores_android)
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp)
            .then(if (LocalGlassAppearance.current) Modifier.glassPanel() else Modifier)
    ) {
        Text(
            text = title,
            style = MaterialTheme.typography.titleMedium,
            modifier = Modifier.padding(start = 16.dp, top = 14.dp, end = 16.dp)
                .semantics { heading() },
        )
        Text(
            text = stringResource(R.string.dicode_optional_install_explainer),
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            style = MaterialTheme.typography.bodyMedium,
            modifier = Modifier.padding(start = 16.dp, top = 5.dp, end = 16.dp),
        )
        val percent = download.fraction?.let { (it * 100).toInt() }
        val failed = download.status == DownloadManager.STATUS_FAILED
        val action = when {
            ready -> R.string.dicode_optional_open_installer
            downloading -> R.string.optional_cores_downloading
            failed -> R.string.dicode_optional_retry
            else -> R.string.dicode_optional_download_full
        }
        val status = when {
            ready -> stringResource(R.string.dicode_optional_ready)
            downloading && percent != null -> stringResource(R.string.dicode_optional_progress, percent)
            failed -> stringResource(R.string.optional_cores_download_failed)
            else -> null
        }
        SettingsMenuItem(
            title = stringResource(action),
            subtitle = status,
            enabled = !downloading,
            onClick = {
                if (!downloading) {
                    try {
                        if (ready) {
                            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) {
                                context.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, "package:${context.packageName}".toUri()))
                            } else {
                                val uri = downloadManager.getUriForDownloadedFile(downloadId)
                                if (uri != null) {
                                    context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, DownloadMime)
                                        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
                                } else {
                                    context.toastError(R.string.optional_cores_download_failed)
                                }
                            }
                        } else {
                            if (downloadId >= 0) downloadManager.remove(downloadId)
                            val name = "DicodePing-$version-universal.apk"
                            val url = "https://github.com/mcodersir/dicodePing/releases/download/v$version/$name"
                            downloadId = downloadManager.enqueue(DownloadManager.Request(url.toUri())
                                .setTitle(title)
                                .setMimeType(DownloadMime)
                                .setDestinationInExternalFilesDir(context, Environment.DIRECTORY_DOWNLOADS, name)
                                .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED))
                            preferences.edit().putLong("id", downloadId).apply()
                        }
                    } catch (_: RuntimeException) {
                        context.toastError(R.string.optional_cores_download_failed)
                    }
                }
            },
        )
        if (downloading) {
            val modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp)
            val fraction = download.fraction
            if (fraction == null) AppLoadingPlaceholder(modifier)
            else LinearProgressIndicator(progress = { fraction }, modifier = modifier)
        }
    }
}
