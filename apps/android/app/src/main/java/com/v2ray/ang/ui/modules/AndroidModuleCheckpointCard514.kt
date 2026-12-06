package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.core.ModuleSettingsCheckpoint514
import com.v2ray.ang.core.ModuleSettingsRecovery514
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
internal fun AndroidModuleCheckpointCard514(
    current: ModulePreferenceRecord?,
    enabled: Boolean,
    onRestored: (ModulePreferenceRecord) -> Unit,
) {
    val context = LocalContext.current.applicationContext
    val job = rememberCoroutineScope()
    var checkpoint by remember { mutableStateOf<ModuleSettingsCheckpoint514.Read?>(null) }
    var preview by remember { mutableStateOf<ModuleSettingsCheckpoint514.Review?>(null) }
    var notice by remember { mutableStateOf<Int?>(null) }
    var busy by remember { mutableStateOf(false) }
    var confirmingSave by remember { mutableStateOf(false) }
    val available = enabled && !busy && current != null && checkpoint != null

    suspend fun refresh() { checkpoint = withContext(Dispatchers.IO) { MmkvManager.readModuleCheckpoint() } }
    LaunchedEffect(Unit) { refresh() }

    fun save(expected: ModulePreferenceRecord) {
        val prior = checkpoint ?: return
        busy = true
        job.launch {
            try {
                val ok = withContext(Dispatchers.IO) {
                    val cancellation = currentCoroutineContext()
                    MmkvManager.saveModuleCheckpoint(expected, prior, cancellation::ensureActive)
                }
                notice = if (ok) R.string.module_checkpoint_saved else R.string.module_checkpoint_failed
                refresh()
            } finally { busy = false }
        }
    }

    fun prepare(saved: ModuleSettingsCheckpoint514.Saved) {
        busy = true
        job.launch {
            try {
                val review = withContext(Dispatchers.IO) { ModuleSettingsRecovery514.review(context, saved) }
                if (review == null) {
                    notice = R.string.module_checkpoint_scope
                    refresh()
                } else if (review.changes().isEmpty()) notice = R.string.module_checkpoint_no_changes
                else preview = review
            } finally { busy = false }
        }
    }

    fun restore(review: ModuleSettingsCheckpoint514.Review) {
        busy = true
        job.launch {
            try {
                val restored = withContext(Dispatchers.IO) {
                    val cancellation = currentCoroutineContext()
                    ModuleSettingsRecovery514.restore(context, review, cancellation::ensureActive)
                }
                notice = if (restored != null) R.string.module_checkpoint_restored else R.string.module_checkpoint_failed
                restored?.let(onRestored)
                refresh()
            } finally { busy = false }
        }
    }

    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier.fillMaxWidth().testTag("module-checkpoint")
            .then(if (glass) Modifier.glassPanel() else Modifier),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(stringResource(R.string.module_checkpoint_title), Modifier.semantics { heading() },
                style = MaterialTheme.typography.titleMedium)
            Text(stringResource(R.string.module_checkpoint_summary), style = MaterialTheme.typography.bodyMedium)
            val state = when (checkpoint) {
                null -> R.string.module_checkpoint_loading
                ModuleSettingsCheckpoint514.Read.Empty -> R.string.module_checkpoint_empty
                ModuleSettingsCheckpoint514.Read.Unavailable -> R.string.module_checkpoint_unavailable
                is ModuleSettingsCheckpoint514.Read.Found -> null
            }
            state?.let { Text(stringResource(it), style = MaterialTheme.typography.bodySmall) }
            notice?.let { Text(stringResource(it), Modifier.testTag("module-checkpoint-status"),
                style = MaterialTheme.typography.bodySmall) }
            TextButton(
                enabled = available,
                onClick = {
                    notice = null
                    // Every replacement is explicit, including a damaged or unreadable prior file.
                    if (checkpoint == ModuleSettingsCheckpoint514.Read.Empty) current?.let(::save)
                    else confirmingSave = true
                },
                modifier = Modifier.testTag("module-checkpoint-save"),
            ) { Text(stringResource(R.string.module_checkpoint_save)) }
            val saved = (checkpoint as? ModuleSettingsCheckpoint514.Read.Found)?.saved
            if (saved != null) TextButton(
                enabled = available,
                onClick = { notice = null; prepare(saved) },
                modifier = Modifier.testTag("module-checkpoint-review"),
            ) { Text(stringResource(R.string.module_checkpoint_review)) }
        }
    }

    if (confirmingSave) AlertDialog(
        onDismissRequest = { confirmingSave = false },
        title = { Text(stringResource(R.string.module_checkpoint_replace)) },
        text = { Text(stringResource(R.string.module_checkpoint_replace_detail)) },
        confirmButton = {
            TextButton(enabled = available, onClick = { confirmingSave = false; current?.let(::save) }) {
                Text(stringResource(R.string.module_checkpoint_save))
            }
        },
        dismissButton = { TextButton(onClick = { confirmingSave = false }) { Text(stringResource(android.R.string.cancel)) } },
    )

    preview?.let { reviewed ->
        AlertDialog(
            onDismissRequest = { preview = null },
            title = { Text(stringResource(R.string.module_checkpoint_review)) },
            text = {
                Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                    Text(stringResource(R.string.module_checkpoint_restore_detail))
                    reviewed.changes().forEach { (module, value) ->
                        Text(stringResource(R.string.smart_apply_detail, stringResource(module.checkpointName()),
                            stringResource(if (value) R.string.smart_preview_target_on else R.string.smart_preview_target_off)))
                        if (module == Module.PostConnectCheck && value) Text(
                            stringResource(R.string.dicode_auto_connection_check_summary),
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }
            },
            confirmButton = {
                TextButton(enabled = available && current == reviewed.baseline,
                    onClick = { preview = null; restore(reviewed) }, modifier = Modifier.testTag("module-checkpoint-confirm")) {
                    Text(stringResource(R.string.module_checkpoint_restore))
                }
            },
            dismissButton = { TextButton(onClick = { preview = null }) { Text(stringResource(android.R.string.cancel)) } },
        )
    }
}

private fun Module.checkpointName(): Int = when (this) {
    Module.Ads -> R.string.connection_modules_ad_block_title
    Module.Trackers -> R.string.connection_modules_trackers_title
    Module.Udp443 -> R.string.connection_modules_udp443_title
    Module.PostConnectCheck -> R.string.dicode_auto_connection_check
}
