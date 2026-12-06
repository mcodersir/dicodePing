package com.v2ray.ang.ui.modules

import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidConnectionTroubleshooter514
import com.v2ray.ang.core.AndroidConnectionTroubleshooter514.Finding
import com.v2ray.ang.core.AndroidModuleCatalogPolicy514
import com.v2ray.ang.core.AndroidSmartRuntime514
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

@Composable
internal fun AndroidConnectionTroubleshooterCard514() {
    val context = LocalContext.current.applicationContext
    val owner = LocalLifecycleOwner.current
    val scope = rememberCoroutineScope()
    var job by remember { mutableStateOf<Job?>(null) }
    var result by remember { mutableStateOf<Finding?>(null) }
    var checking by remember { mutableStateOf(false) }
    var attempt by remember { mutableIntStateOf(0) }
    DisposableEffect(owner) {
        fun reset() {
            attempt++
            job?.cancel()
            job = null
            checking = false
            result = null
        }
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_PAUSE) reset()
        }
        owner.lifecycle.addObserver(observer)
        onDispose {
            owner.lifecycle.removeObserver(observer)
            reset()
        }
    }

    Text(stringResource(R.string.module_troubleshooter_title), style = MaterialTheme.typography.titleMedium)
    Text(stringResource(R.string.module_troubleshooter_scope), style = MaterialTheme.typography.bodyMedium)
    TextButton(
        onClick = {
            if (!checking && owner.lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED)) {
                checking = true
                result = null
                val id = ++attempt
                job = scope.launch {
                    try {
                        val checked = withContext(Dispatchers.IO) {
                            AndroidConnectionTroubleshooter514(
                                eligible = { AndroidModuleCatalogPolicy514.current.supportsTroubleshootPreflight() },
                                inspectSelectedRoute = { AndroidSmartRuntime514.read(context).troubleshootFinding() },
                            ).inspect()
                        }
                        if (id == attempt) result = checked
                    } finally {
                        if (id == attempt) checking = false
                    }
                }
            }
        },
        enabled = !checking,
        modifier = Modifier.testTag("module-troubleshooter-inspect"),
    ) { Text(stringResource(R.string.module_troubleshooter_inspect)) }
    result?.let {
        Text(
            text = stringResource(it.resource()),
            modifier = Modifier.testTag("module-troubleshooter-result"),
            style = MaterialTheme.typography.bodyMedium,
        )
    }
}

private fun AndroidSmartRuntime514.State.troubleshootFinding(): Finding = when (this) {
    is AndroidSmartRuntime514.State.Ready -> Finding.LocallyQualified
    is AndroidSmartRuntime514.State.Unavailable -> when (reason) {
        AndroidSmartRuntime514.Reason.NoSelection -> Finding.NoSelection
        AndroidSmartRuntime514.Reason.UnknownSelection -> Finding.UnreadableSelection
        AndroidSmartRuntime514.Reason.UnsupportedMode -> Finding.UnsupportedMode
        AndroidSmartRuntime514.Reason.Imported -> Finding.Imported
        AndroidSmartRuntime514.Reason.Complex -> Finding.Complex
        AndroidSmartRuntime514.Reason.AdditionalCore -> Finding.OtherCore
        AndroidSmartRuntime514.Reason.InvalidGraph, AndroidSmartRuntime514.Reason.NoBlockRoute -> Finding.UnverifiedGraph
        AndroidSmartRuntime514.Reason.Storage -> Finding.StorageUnavailable
        AndroidSmartRuntime514.Reason.Stale -> Finding.ChangedDuringReview
    }
}

private fun Finding.resource(): Int = when (this) {
    Finding.Unavailable -> R.string.module_troubleshooter_unavailable
    Finding.NoSelection -> R.string.module_troubleshooter_no_selection
    Finding.UnreadableSelection -> R.string.module_troubleshooter_unreadable
    Finding.UnsupportedMode -> R.string.module_troubleshooter_mode
    Finding.Imported -> R.string.module_troubleshooter_imported
    Finding.Complex -> R.string.module_troubleshooter_complex
    Finding.OtherCore -> R.string.module_troubleshooter_other_core
    Finding.UnverifiedGraph -> R.string.module_troubleshooter_graph
    Finding.StorageUnavailable -> R.string.module_troubleshooter_storage
    Finding.ChangedDuringReview -> R.string.module_troubleshooter_changed
    Finding.LocallyQualified -> R.string.module_troubleshooter_qualified
}
