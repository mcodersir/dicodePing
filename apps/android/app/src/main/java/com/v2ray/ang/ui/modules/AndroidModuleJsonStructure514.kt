package com.v2ray.ang.ui.modules

import android.content.ClipboardManager
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidOfflineConfigAction514
import com.v2ray.ang.core.ModuleJsonStructure514
import com.v2ray.ang.core.ModuleJsonStructure514.Core
import com.v2ray.ang.core.ModuleJsonStructure514.Reason
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
internal fun AndroidModuleJsonStructure514() {
    var open by remember { mutableStateOf(false) }
    Column(
        Modifier.fillMaxWidth().padding(14.dp),
        verticalArrangement = Arrangement.spacedBy(4.dp),
    ) {
        Text(stringResource(R.string.module_json_title), Modifier.semantics { heading() },
            style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.module_json_scope), style = MaterialTheme.typography.bodyMedium)
        TextButton(onClick = { open = true }, modifier = Modifier.testTag("module-json-open")) {
            Text(stringResource(R.string.module_json_open))
        }
    }
    if (open) ModuleJsonStructureDialog514 { open = false }
}

@Composable
private fun ModuleJsonStructureDialog514(close: () -> Unit) {
    val context = LocalContext.current
    val job = rememberCoroutineScope()
    var engine by remember { mutableStateOf<Core?>(null) }
    var pasted by remember { mutableStateOf<String?>(null) }
    var result by remember { mutableStateOf<Reason?>(null) }
    var missingText by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var work by remember { mutableStateOf<Job?>(null) }
    var actionMessage by remember { mutableStateOf<Int?>(null) }

    fun clear() { pasted = null; result = null; missingText = false; actionMessage = null }
    fun dismiss() {
        work?.cancel()
        clear()
        close()
    }
    fun paste() {
        clear()
        // Only a deliberate user action reads the clipboard. No URI or Intent is dereferenced.
        val item = runCatching {
            val clipboard = context.getSystemService(ClipboardManager::class.java)
            val clip = clipboard?.primaryClip?.takeIf { it.itemCount == 1 } ?: return@runCatching null
            clip.getItemAt(0).text
        }.getOrNull()
        if (item == null) { missingText = true; return }
        if (item.length > ModuleJsonStructure514.MaxBytes) { result = Reason.TooLarge; return }
        busy = true
        work = job.launch {
            try {
                val accepted = withContext(Dispatchers.Default) {
                    val text = item.toString()
                    ModuleJsonStructure514.inputLimit(text)?.let { it to null } ?: (null to text)
                }
                result = accepted.first
                pasted = accepted.second
            } finally { busy = false }
        }
    }

    fun check() {
        val selected = engine ?: return
        val input = pasted ?: return
        busy = true
        result = null
        actionMessage = null
        work = job.launch {
            try {
                when (val checked = AndroidOfflineConfigAction514.shared.check(input, selected)) {
                    is AndroidOfflineConfigAction514.Result.Checked -> result = checked.reason
                    AndroidOfflineConfigAction514.Result.Busy -> actionMessage = R.string.module_json_busy
                    AndroidOfflineConfigAction514.Result.Unavailable -> actionMessage = R.string.module_json_unavailable
                }
            } finally {
                // Check once; explicit re-paste is required for another run.
                pasted = null
                busy = false
            }
        }
    }

    AlertDialog(
        onDismissRequest = ::dismiss,
        title = { Text(stringResource(R.string.module_json_title)) },
        text = {
            Column(
                Modifier.fillMaxWidth().verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(5.dp),
            ) {
                Text(stringResource(R.string.module_json_scope))
                Text(stringResource(R.string.module_json_choose_core), style = MaterialTheme.typography.labelLarge)
                Column(Modifier.selectableGroup()) {
                    Core.entries.forEach { core ->
                        Row(
                            Modifier.fillMaxWidth().testTag("module-json-core-${core.name}")
                                .selectable(engine == core, enabled = !busy, role = Role.RadioButton, onClick = {
                                    if (engine != core) { engine = core; result = null }
                                }).padding(vertical = 8.dp),
                            verticalAlignment = Alignment.CenterVertically,
                            horizontalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            RadioButton(selected = engine == core, onClick = null, enabled = !busy)
                            Text(stringResource(if (core == Core.Xray) R.string.module_json_xray else R.string.module_json_singbox))
                        }
                    }
                }
                TextButton(onClick = ::paste, enabled = !busy, modifier = Modifier.testTag("module-json-paste")) {
                    Text(stringResource(R.string.module_json_paste))
                }
                if (pasted != null) {
                    Text(stringResource(R.string.module_json_loaded), Modifier.testTag("module-json-loaded"), style = MaterialTheme.typography.bodySmall)
                    TextButton(onClick = ::clear, enabled = !busy) { Text(stringResource(R.string.module_manager_clear)) }
                }
                if (missingText) Text(stringResource(R.string.module_json_clipboard_plain), Modifier.testTag("module-json-result"))
                result?.let { Text(stringResource(it.label()), Modifier.testTag("module-json-result")) }
                actionMessage?.let { Text(stringResource(it), Modifier.testTag("module-json-result")) }
            }
        },
        confirmButton = {
            TextButton(onClick = ::check, enabled = engine != null && pasted != null && !busy,
                modifier = Modifier.testTag("module-json-check")) { Text(stringResource(R.string.module_json_check)) }
        },
        dismissButton = { TextButton(onClick = ::dismiss, modifier = Modifier.testTag("module-json-close")) { Text(stringResource(R.string.module_json_close)) } },
    )
}

@StringRes
private fun Reason.label(): Int = when (this) {
    Reason.Passed -> R.string.module_json_pass
    Reason.Empty -> R.string.module_json_empty
    Reason.TooLarge -> R.string.module_json_too_large
    Reason.Malformed -> R.string.module_json_malformed
    Reason.TooDeep -> R.string.module_json_too_deep
    Reason.DuplicateKey -> R.string.module_json_duplicate_key
    Reason.RootObject -> R.string.module_json_root
    Reason.OutboundsRequired -> R.string.module_json_outbounds
    Reason.OutboundObject -> R.string.module_json_outbound_object
    Reason.OutboundKind -> R.string.module_json_outbound_kind
    Reason.InboundsArray -> R.string.module_json_inbounds
    Reason.InboundObject -> R.string.module_json_inbound_object
    Reason.InboundKind -> R.string.module_json_inbound_kind
    Reason.TagType -> R.string.module_json_tag_type
    Reason.DuplicateTag -> R.string.module_json_duplicate_tag
}
