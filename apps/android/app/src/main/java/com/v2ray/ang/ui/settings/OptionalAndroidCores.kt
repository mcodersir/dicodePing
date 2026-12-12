package com.v2ray.ang.ui.settings

import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.content.Intent
import android.os.Build
import android.provider.Settings
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.net.toUri
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.currentStateAsState
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.SettingsMenuItem
import com.v2ray.ang.ui.compose.glassPanel
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal enum class OptionalCorePhase { IDLE, DOWNLOADING, READY, INSTALLING, CANCELED, FAILED, DECLINED, PERMISSION }

private class OptionalCoreUiOwner {
    var job: Job? = null
    var file: File? = null
    fun removeFile() { file?.delete(); file = null }
}

@Composable
internal fun OptionalAndroidCores(showInstalledPackage: Boolean = false) {
    val context = LocalContext.current
    if (context.packageName != OptionalCoreSplitPolicy.APPLICATION_ID) return
    val activity = remember(context) { context.hostActivity() }
    val owner = LocalLifecycleOwner.current
    val lifecycle = owner.lifecycle
    val lifecycleState by lifecycle.currentStateAsState()
    val app = context.applicationContext
    val scope = rememberCoroutineScope()
    val operation = remember(app) { OptionalCoreUiOwner() }
    var choice by remember(app) { mutableStateOf<OptionalCoreChoice?>(null) }
    var phase by remember(app) { mutableStateOf(OptionalCorePhase.IDLE) }
    var progress by remember(app) { mutableFloatStateOf(0f) }
    var confirm by remember(app) { mutableStateOf(false) }
    LaunchedEffect(lifecycleState, app) {
        if (lifecycleState == Lifecycle.State.RESUMED || choice == null) {
            choice = withContext(Dispatchers.IO) { OptionalCoreSplitCatalogReader.choose(app) }
        }
    }
    DisposableEffect(operation) {
        onDispose {
            operation.job?.cancel()
            operation.removeFile()
        }
    }
    val current = choice
    val artifact = current?.artifact
    OptionalCoreDownloadCard(
        offer = current?.offer,
        phase = phase,
        progress = progress,
        onPrimaryAction = primary@ {
            if (artifact == null || operation.job?.isActive == true || activity == null) return@primary
            if (phase in setOf(OptionalCorePhase.READY, OptionalCorePhase.PERMISSION, OptionalCorePhase.DECLINED) &&
                operation.file != null) {
                confirm = true
            } else {
                operation.removeFile()
                phase = OptionalCorePhase.DOWNLOADING
                progress = 0f
                operation.job = scope.launch {
                    try {
                        operation.file = OptionalCoreSplitDelivery.download(app, artifact) { progress = it }
                        phase = if (operation.file == null) OptionalCorePhase.FAILED else OptionalCorePhase.READY
                    } catch (cancelled: CancellationException) {
                        throw cancelled
                    } catch (_: Exception) {
                        phase = OptionalCorePhase.FAILED
                    }
                }
            }
        },
        onCancel = {
            operation.job?.cancel()
            operation.removeFile()
            phase = OptionalCorePhase.CANCELED
        },
        showVersionSummary = showInstalledPackage,
    )
    if (confirm && artifact != null && activity != null) {
        GlassAlertDialog(
            onDismissRequest = { confirm = false },
            title = { Text(stringResource(R.string.optional_split_confirm_title)) },
            text = { Text(stringResource(R.string.optional_split_confirm_body)) },
            confirmButton = {
                TextButton(onClick = install@ {
                    confirm = false
                    val file = operation.file ?: return@install
                    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !app.packageManager.canRequestPackageInstalls()) {
                        try {
                            activity.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                                "package:${app.packageName}".toUri()))
                            phase = OptionalCorePhase.PERMISSION
                        } catch (_: RuntimeException) { phase = OptionalCorePhase.FAILED }
                        return@install
                    }
                    phase = OptionalCorePhase.INSTALLING
                    operation.job = scope.launch {
                        val approved = AtomicBoolean(true)
                        try {
                            val result = OptionalCoreSplitDelivery.install(activity, artifact, file) {
                                approved.get() && lifecycle.currentState == Lifecycle.State.RESUMED
                            }
                            when (result) {
                                OptionalCoreInstallOutcome.INSTALLED -> {
                                    choice = OptionalCoreChoice(OptionalCoreOffer.INSTALLED)
                                    phase = OptionalCorePhase.IDLE
                                    operation.removeFile()
                                }
                                OptionalCoreInstallOutcome.DECLINED -> phase = OptionalCorePhase.DECLINED
                                OptionalCoreInstallOutcome.FAILED -> {
                                    phase = OptionalCorePhase.FAILED
                                    operation.removeFile()
                                }
                            }
                        } finally { approved.set(false) }
                    }
                }) { Text(stringResource(R.string.optional_split_confirm_action)) }
            },
            dismissButton = {
                TextButton(onClick = { confirm = false }) { Text(stringResource(android.R.string.cancel)) }
            },
        )
    }
}

@Composable
internal fun OptionalCoreDownloadCard(
    offer: OptionalCoreOffer?,
    phase: OptionalCorePhase,
    progress: Float,
    onPrimaryAction: () -> Unit,
    onCancel: () -> Unit,
    showVersionSummary: Boolean = false,
) {
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp)
            .then(if (LocalGlassAppearance.current) Modifier.glassPanel() else Modifier)
    ) {
        Text(
            text = stringResource(R.string.optional_cores_android),
            style = MaterialTheme.typography.titleMedium,
            modifier = Modifier.padding(start = 16.dp, top = 14.dp, end = 16.dp).semantics { heading() },
        )
        Text(
            text = stringResource(if (showVersionSummary) R.string.optional_split_updates_summary else R.string.optional_split_description),
            color = MaterialTheme.colorScheme.onSurfaceVariant,
            style = MaterialTheme.typography.bodyMedium,
            modifier = Modifier.padding(start = 16.dp, top = 5.dp, end = 16.dp, bottom = 8.dp),
        )
        when (offer) {
            null -> AppLoadingPlaceholder(Modifier.fillMaxWidth().padding(16.dp))
            OptionalCoreOffer.INSTALLED, OptionalCoreOffer.INCOMPATIBLE, OptionalCoreOffer.NOT_PUBLISHED ->
                Text(
                    text = stringResource(when (offer) {
                        OptionalCoreOffer.INSTALLED -> R.string.optional_split_installed
                        OptionalCoreOffer.INCOMPATIBLE -> R.string.optional_split_incompatible
                        else -> R.string.optional_split_not_published
                    }),
                    style = MaterialTheme.typography.bodyMedium,
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 12.dp),
                )
            OptionalCoreOffer.AVAILABLE -> {
                val action = when (phase) {
                    OptionalCorePhase.DOWNLOADING -> R.string.optional_split_downloading
                    OptionalCorePhase.INSTALLING -> R.string.optional_split_installing
                    OptionalCorePhase.READY, OptionalCorePhase.DECLINED, OptionalCorePhase.PERMISSION -> R.string.optional_split_confirm_action
                    OptionalCorePhase.FAILED -> R.string.optional_split_retry
                    else -> R.string.optional_split_download
                }
                val status = when (phase) {
                    OptionalCorePhase.DOWNLOADING -> stringResource(R.string.dicode_optional_progress, (100 * progress).toInt())
                    OptionalCorePhase.READY -> stringResource(R.string.optional_split_ready)
                    OptionalCorePhase.CANCELED -> stringResource(R.string.dicode_optional_canceled)
                    OptionalCorePhase.FAILED -> stringResource(R.string.optional_split_failed)
                    OptionalCorePhase.DECLINED -> stringResource(R.string.optional_split_declined)
                    OptionalCorePhase.PERMISSION -> stringResource(R.string.optional_split_permission)
                    else -> null
                }
                SettingsMenuItem(
                    title = stringResource(action),
                    subtitle = status,
                    enabled = phase != OptionalCorePhase.DOWNLOADING && phase != OptionalCorePhase.INSTALLING,
                    onClick = onPrimaryAction,
                )
                if (phase == OptionalCorePhase.DOWNLOADING || phase == OptionalCorePhase.READY ||
                    phase == OptionalCorePhase.PERMISSION || phase == OptionalCorePhase.DECLINED) {
                    SettingsMenuItem(title = stringResource(if (phase == OptionalCorePhase.DOWNLOADING)
                        R.string.dicode_optional_cancel else R.string.optional_split_discard), onClick = onCancel)
                }
                if (phase == OptionalCorePhase.DOWNLOADING) {
                    LinearProgressIndicator(progress = { progress.coerceIn(0f, 1f) },
                        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp))
                }
            }
        }
    }
}

private tailrec fun Context.hostActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> if (baseContext === this) null else baseContext?.hostActivity()
    else -> null
}
