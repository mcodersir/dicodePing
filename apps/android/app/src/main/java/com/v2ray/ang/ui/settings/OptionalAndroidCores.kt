package com.v2ray.ang.ui.settings

import android.app.DownloadManager
import android.content.Context
import android.os.Environment
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.Arrangement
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
import androidx.compose.runtime.rememberCoroutineScope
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
import java.util.UUID
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

private const val DownloadMime = "application/vnd.android.package-archive"
private data class DownloadState(val status: Int = 0, val fraction: Float? = null)

@Composable
internal fun OptionalAndroidCores(showInstalledPackage: Boolean = false) {
    val context = LocalContext.current
    val nativeDir = context.applicationInfo.nativeLibraryDir
    if (context.packageName != "ir.dicode.ping.fdroid" || !File(nativeDir, "libdicodefox.so").exists()) return
    val singBoxInstalled = File(nativeDir, "libsingbox.so").isFile
    val aetherInstalled = File(nativeDir, "libaether.so").isFile
    val fullInstalled = singBoxInstalled && aetherInstalled
    if (fullInstalled) {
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
                OptionalCoreAvailability(true, true, Modifier.padding(top = 10.dp))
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
    var canceled by rememberSaveable { mutableStateOf(false) }
    var rejected by remember(downloadId) { mutableStateOf(false) }
    var opening by remember { mutableStateOf(false) }
    var canceling by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    LaunchedEffect(downloadId) {
        val trackedId = downloadId
        if (trackedId < 0) return@LaunchedEffect
        while (true) {
            val result = withContext(Dispatchers.IO) {
                runCatching {
                    downloadManager.query(DownloadManager.Query().setFilterById(trackedId))?.use { cursor ->
                        if (!cursor.moveToFirst()) return@use null
                        val status = cursor.getInt(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
                        val total = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
                        val received = cursor.getLong(cursor.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
                        DownloadState(status, if (total > 0) (received.toDouble() / total).toFloat().coerceIn(0f, 1f) else null)
                    }
                }.getOrNull() ?: DownloadState(DownloadManager.STATUS_FAILED)
            }
            // Ignore a late poll if the user already replaced or canceled the request.
            if (downloadId != trackedId) break
            download = result
            if (result.status == DownloadManager.STATUS_FAILED || result.status == DownloadManager.STATUS_SUCCESSFUL) break
            delay(750)
        }
    }

    val transfer = OptionalCoreTransfer(
        id = downloadId, status = download.status, fraction = download.fraction, canceled = canceled,
        rejected = rejected, opening = opening, canceling = canceling,
    )
    val title = stringResource(R.string.optional_cores_android)
    OptionalCoreDownloadCard(
        singBoxInstalled, aetherInstalled, transfer,
        onPrimaryAction = {
            if (!opening && !canceling && transfer.canUsePrimary) {
                if (transfer.ready) {
                    val id = downloadId
                    opening = true
                    scope.launch {
                        try {
                            if (!openVerifiedOptionalPackage(context, downloadManager, id, version)) rejected = true
                        } catch (cancelled: CancellationException) {
                            throw cancelled
                        } catch (_: RuntimeException) {
                            context.toastError(R.string.dicode_upgrade_installer_failed)
                        } finally {
                            opening = false
                        }
                    }
                } else {
                    try {
                        // A unique destination makes retry independent of an earlier transfer.
                        val name = "optional-${UUID.randomUUID()}.apk"
                        val url = "https://github.com/mcodersir/dicodePing/releases/download/v$version/DicodePing-$version-universal.apk"
                        val before = downloadId
                        downloadId = downloadManager.enqueue(DownloadManager.Request(url.toUri())
                            .setTitle(title)
                            .setMimeType(DownloadMime)
                            .setDestinationInExternalFilesDir(context, Environment.DIRECTORY_DOWNLOADS, name)
                            .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE))
                        preferences.edit().putLong("id", downloadId).apply()
                        canceled = false
                        rejected = false
                        if (before >= 0) runCatching { downloadManager.remove(before) }
                    } catch (_: RuntimeException) {
                        context.toastError(R.string.optional_cores_download_failed)
                    }
                }
            }
        },
        onCancel = {
            if (!canceling && downloadId >= 0 && transfer.canCancel) {
                canceling = true
                // Scope cancellation to the tracked APK transfer, not the installed app or core files.
                try {
                    cancelOptionalDownload(downloadId, { id -> downloadManager.remove(id) }) {
                        preferences.edit().remove("id").apply()
                        downloadId = -1
                        canceled = true
                    }
                } catch (_: RuntimeException) {
                    context.toastError(R.string.dicode_optional_cancel_failed)
                } finally {
                    canceling = false
                }
            }
        },
    )
}

internal data class OptionalCoreTransfer(
    val id: Long = -1,
    val status: Int = 0,
    val fraction: Float? = null,
    val canceled: Boolean = false,
    val rejected: Boolean = false,
    val opening: Boolean = false,
    val canceling: Boolean = false,
) {
    val ready: Boolean get() = id >= 0 && status == DownloadManager.STATUS_SUCCESSFUL && !rejected
    val failed: Boolean get() = id >= 0 && (status == DownloadManager.STATUS_FAILED || rejected)
    val downloading: Boolean get() = id >= 0 && !ready && !failed
    val canUsePrimary: Boolean get() = !downloading && !opening && !canceling
    val canCancel: Boolean get() = downloading && !canceling
}

@Composable
internal fun OptionalCoreDownloadCard(
    singBoxInstalled: Boolean,
    aetherInstalled: Boolean,
    transfer: OptionalCoreTransfer,
    onPrimaryAction: () -> Unit,
    onCancel: () -> Unit,
) {
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp)
            .then(if (LocalGlassAppearance.current) Modifier.glassPanel() else Modifier)
    ) {
        Text(
            text = stringResource(R.string.optional_cores_android),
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
        OptionalCoreAvailability(singBoxInstalled, aetherInstalled, Modifier.padding(start = 16.dp, top = 10.dp, end = 16.dp))
        val percent = transfer.fraction?.let { (it * 100).toInt() }
        val action = when {
            transfer.canceling -> R.string.dicode_optional_canceling
            transfer.opening -> R.string.dicode_upgrade_checking_package
            transfer.ready -> R.string.dicode_optional_open_installer
            transfer.downloading -> R.string.optional_cores_downloading
            transfer.failed -> R.string.dicode_optional_retry
            else -> R.string.dicode_optional_download_full
        }
        val status = when {
            transfer.ready -> stringResource(R.string.dicode_optional_ready)
            transfer.downloading && percent != null -> stringResource(R.string.dicode_optional_progress, percent)
            transfer.failed && transfer.rejected -> stringResource(R.string.dicode_optional_rejected)
            transfer.failed -> stringResource(R.string.optional_cores_download_failed)
            transfer.canceled -> stringResource(R.string.dicode_optional_canceled)
            else -> null
        }
        SettingsMenuItem(
            title = stringResource(action),
            subtitle = status,
            enabled = transfer.canUsePrimary,
            onClick = onPrimaryAction,
        )
        if (transfer.downloading) {
            SettingsMenuItem(
                title = stringResource(R.string.dicode_optional_cancel),
                enabled = transfer.canCancel,
                onClick = onCancel,
            )
            val modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp)
            val fraction = transfer.fraction
            if (fraction == null) AppLoadingPlaceholder(modifier)
            else LinearProgressIndicator(progress = { fraction }, modifier = modifier)
        }
    }
}


@Composable
private fun OptionalCoreAvailability(singBoxInstalled: Boolean, aetherInstalled: Boolean, modifier: Modifier = Modifier) {
    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        listOf("sing-box" to singBoxInstalled, "Aether" to aetherInstalled).forEach { (name, installed) ->
            Text(
                text = stringResource(if (installed) R.string.dicode_optional_core_installed else R.string.dicode_optional_core_in_full, name),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurface,
            )
        }
    }
}
