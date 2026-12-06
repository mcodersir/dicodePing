package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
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
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidModuleDomainExceptions514
import com.v2ray.ang.core.AndroidSmartRuntime514
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.ModuleDomainExceptions514
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
internal fun AndroidModuleDomainExceptionsCard514(enabled: Boolean) {
    val context = LocalContext.current.applicationContext
    val job = rememberCoroutineScope()
    var review by remember { mutableStateOf<AndroidModuleDomainExceptions514.Review?>(null) }
    var selected by remember { mutableStateOf(ModuleDomainExceptions514.Families.Empty) }
    var confirming by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var notice by remember { mutableStateOf<Int?>(null) }
    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier.fillMaxWidth().then(if (glass) Modifier.glassPanel() else Modifier),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(stringResource(R.string.module_family_title), Modifier.semantics { heading() },
                style = MaterialTheme.typography.titleMedium)
            Text(stringResource(R.string.module_family_description), style = MaterialTheme.typography.bodyMedium)
            notice?.let { Text(stringResource(it), Modifier.testTag("module-family-status"),
                style = MaterialTheme.typography.bodySmall) }
            TextButton(
                enabled = enabled && !busy,
                modifier = Modifier.testTag("module-family-open"),
                onClick = {
                    notice = null
                    busy = true
                    job.launch {
                        try {
                            when (val state = withContext(Dispatchers.IO) { AndroidModuleDomainExceptions514.review(context) }) {
                                is AndroidModuleDomainExceptions514.State.Ready -> {
                                    selected = state.review.saved.families
                                    review = state.review
                                    confirming = false
                                }
                                is AndroidModuleDomainExceptions514.State.Unavailable -> notice = when (state.reason) {
                                    AndroidSmartRuntime514.Reason.Storage, AndroidSmartRuntime514.Reason.Stale ->
                                        R.string.module_family_retry
                                    else -> R.string.module_family_scope
                                }
                            }
                        } finally { busy = false }
                    }
                },
            ) { Text(stringResource(R.string.module_family_open)) }
        }
    }

    val reviewed = review ?: return
    if (!confirming) {
        AlertDialog(
            onDismissRequest = { review = null },
            title = { Text(stringResource(R.string.module_family_title)) },
            text = {
                Column(Modifier.heightIn(max = 360.dp).verticalScroll(rememberScrollState())) {
                    Text(stringResource(R.string.module_family_select_help))
                    TextButton(onClick = { selected = ModuleDomainExceptions514.Families.Empty },
                        modifier = Modifier.testTag("module-family-clear")) {
                        Text(stringResource(R.string.module_family_clear))
                    }
                    val items = ConnectionAdBlock.families
                    items.forEachIndexed { index, family ->
                        if (index == 0 || index == ConnectionAdBlock.adFamilies.size) Text(
                            stringResource(if (index == 0) R.string.connection_modules_ad_block_title
                                else R.string.connection_modules_trackers_title),
                            Modifier.semantics { heading() }, style = MaterialTheme.typography.titleSmall,
                        )
                        val checked = selected.contains(index)
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp)
                                .testTag("module-family-option-$index")
                                .toggleable(value = checked, role = Role.Checkbox, onValueChange = { selected = selected.toggled(index) }),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            Checkbox(checked, onCheckedChange = null)
                            Text(family, Modifier.padding(start = 8.dp), style = TextStyle(textDirection = TextDirection.Ltr))
                        }
                    }
                }
            },
            confirmButton = {
                TextButton(enabled = selected != reviewed.saved.families, onClick = { confirming = true },
                    modifier = Modifier.testTag("module-family-review")) { Text(stringResource(R.string.module_family_review)) }
            },
            dismissButton = { TextButton(onClick = { review = null }) { Text(stringResource(android.R.string.cancel)) } },
        )
    } else {
        AlertDialog(
            onDismissRequest = { confirming = false },
            title = { Text(stringResource(R.string.module_family_review)) },
            text = {
                Column(Modifier.heightIn(max = 360.dp).verticalScroll(rememberScrollState()),
                    verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(stringResource(R.string.module_family_apply_help))
                    if (selected.indices().isEmpty()) Text(stringResource(R.string.module_family_clear_summary))
                    selected.indices().forEach { index ->
                        Text(ConnectionAdBlock.families[index], style = TextStyle(textDirection = TextDirection.Ltr))
                    }
                }
            },
            confirmButton = {
                TextButton(
                    modifier = Modifier.testTag("module-family-save"),
                    onClick = {
                        val choice = selected
                        review = null
                        confirming = false
                        busy = true
                        job.launch {
                            try {
                                val ok = withContext(Dispatchers.IO) {
                                    val cancellation = currentCoroutineContext()
                                    AndroidModuleDomainExceptions514.save(context, reviewed, choice, cancellation::ensureActive)
                                }
                                notice = if (ok) R.string.module_family_saved else R.string.module_family_retry
                            } finally { busy = false }
                        }
                    },
                ) { Text(stringResource(R.string.module_family_save)) }
            },
            dismissButton = {
                TextButton(onClick = { confirming = false }) { Text(stringResource(R.string.module_family_back)) }
            },
        )
    }
}
