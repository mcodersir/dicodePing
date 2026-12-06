package com.v2ray.ang.ui.modules

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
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
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidModuleStatus514
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.service.VpnSplitMode
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import kotlinx.coroutines.awaitCancellation
import java.util.UUID

/** Reads only an already-running daemon. Opening this card never starts a service or probe. */
@Composable
internal fun AndroidModuleRuntimeStatusCard514(showBatterySaver: Boolean = false, showVpnLockdown: Boolean = true) {
    val context = LocalContext.current.applicationContext
    val owner = LocalLifecycleOwner.current
    var status by remember { mutableStateOf<AndroidModuleStatus514.Snapshot?>(null) }
    var confirmClear by remember { mutableStateOf(false) }
    var clearHistory by remember { mutableStateOf<(() -> Unit)?>(null) }
    LaunchedEffect(context, owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.STARTED) {
            var pending: String? = null
            var refreshAllowed = true
            fun invalidate() {
                pending = null
                status = null
                confirmClear = false
            }
            fun request(what: Int = AppConfig.MSG_MODULE_RUNTIME_REQUEST) {
                invalidate()
                val nonce = UUID.randomUUID().toString()
                pending = nonce
                MessageHelper.sendMsg2Service(context, what, nonce)
            }
            val receiver = object : BroadcastReceiver() {
                override fun onReceive(context: Context?, intent: Intent?) {
                    when (intent?.getIntExtra("key", 0)) {
                        AppConfig.MSG_MODULE_RUNTIME_RESPONSE -> {
                            if (pending == null || intent.getStringExtra(MessageHelper.EXTRA_REQUEST_ID) != pending) return
                            pending = null
                            status = AndroidModuleStatus514.decode(intent.getStringExtra("content").orEmpty())
                        }
                        AppConfig.MSG_STATE_CONNECTING, AppConfig.MSG_STATE_START_FAILURE,
                        AppConfig.MSG_STATE_NOT_RUNNING, AppConfig.MSG_STATE_STOP_SUCCESS -> {
                            // A previous connection cannot keep claiming its modules are active.
                            refreshAllowed = false
                            invalidate()
                        }
                        AppConfig.MSG_STATE_START_SUCCESS, AppConfig.MSG_STATE_RUNNING -> {
                            refreshAllowed = true
                            request()
                        }
                        AppConfig.MSG_MODULE_RUNTIME_CHANGED -> if (refreshAllowed) request()
                    }
                }
            }
            status = null
            ContextCompat.registerReceiver(context, receiver, IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY),
                ContextCompat.RECEIVER_NOT_EXPORTED)
            try {
                clearHistory = { request(AppConfig.MSG_MODULE_CHECK_HISTORY_CLEAR) }
                request()
                awaitCancellation()
            } finally {
                clearHistory = null
                invalidate()
                context.unregisterReceiver(receiver)
            }
        }
    }

    if (confirmClear && status?.recentChecks?.isNotEmpty() == true) {
        AlertDialog(
            onDismissRequest = { confirmClear = false },
            title = { Text(stringResource(R.string.module_runtime_clear_history)) },
            text = { Text(stringResource(R.string.module_runtime_clear_history_confirmation)) },
            confirmButton = {
                TextButton(onClick = {
                    confirmClear = false
                    clearHistory?.invoke()
                }, modifier = Modifier.testTag("module-runtime-history-confirm")) {
                    Text(stringResource(R.string.module_runtime_clear_history))
                }
            },
            dismissButton = {
                TextButton(onClick = { confirmClear = false }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
        )
    }

    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier.fillMaxWidth().then(if (glass) Modifier.glassPanel() else Modifier),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(stringResource(R.string.module_manager_live_title),
                modifier = Modifier.semantics { heading() }, style = MaterialTheme.typography.titleMedium)
            if (showVpnLockdown) AndroidVpnLockdownCard514()
            val live = status
            if (showBatterySaver) AndroidBatterySaverCard514(live)
            if (live == null) {
                Text(stringResource(R.string.module_manager_live_unknown), style = MaterialTheme.typography.bodyMedium)
            } else {
                Text(stringResource(R.string.module_runtime_saved_separate), style = MaterialTheme.typography.bodySmall)
                live.states.forEach { row ->
                    val label = when (row.moduleId) {
                        "ad_block" -> R.string.connection_modules_ad_block_title
                        "anti_tracking" -> R.string.connection_modules_trackers_title
                        "udp_443_block" -> R.string.connection_modules_udp443_title
                        else -> R.string.dicode_auto_connection_check
                    }
                    val state = androidModuleRuntimeCopy514(row.reason, row.moduleId).resource
                    Text(stringResource(R.string.module_runtime_status_row, stringResource(label), stringResource(state)),
                        Modifier.testTag("module-runtime-${row.moduleId}"), style = MaterialTheme.typography.bodyMedium)
                }
                live.splitTunnel?.let { split ->
                    val note = when (split.mode) {
                        VpnSplitMode.AllowSelected -> stringResource(
                            R.string.module_split_live_allow, split.appliedApps, split.unavailableApps,
                        )
                        VpnSplitMode.BypassSelected -> stringResource(R.string.module_split_live_bypass, split.appliedApps)
                        VpnSplitMode.Disabled -> null
                    }
                    if (note != null) Text(note, Modifier.testTag("module-runtime-split-tunnel"),
                        style = MaterialTheme.typography.bodyMedium)
                }
                if (live.recentChecks.isNotEmpty()) {
                    Text(stringResource(R.string.module_runtime_recent_checks),
                        Modifier.semantics { heading() }, style = MaterialTheme.typography.titleSmall)
                    live.recentChecks.forEachIndexed { index, check ->
                        val label = when (check.result) {
                            AndroidModuleStatus514.CheckResult.Passed -> stringResource(
                                R.string.module_runtime_check_response, check.responseMs!!,
                            )
                            AndroidModuleStatus514.CheckResult.NoResult -> stringResource(R.string.module_runtime_check_no_result)
                            AndroidModuleStatus514.CheckResult.Failed -> stringResource(R.string.module_runtime_check_failed)
                        }
                        val scope = if (index == 0 && live.newestIsCurrent) {
                            R.string.module_runtime_current_check
                        } else R.string.module_runtime_earlier_check
                        Text(stringResource(scope, label), Modifier.testTag("module-runtime-recent-check-$index"),
                            style = MaterialTheme.typography.bodySmall)
                    }
                    TextButton(onClick = { confirmClear = true }, enabled = clearHistory != null,
                        modifier = Modifier.testTag("module-runtime-history-clear")) {
                        Text(stringResource(R.string.module_runtime_clear_history))
                    }
                }
            }
        }
    }
}
