package com.v2ray.ang.ui.modules

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.Build
import androidx.activity.compose.LocalActivity
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidVpnLockdownEvidence514
import com.v2ray.ang.core.AndroidVpnLockdownEvidence514.Status
import com.v2ray.ang.core.AndroidVpnLockdownPlatform514
import com.v2ray.ang.helper.MessageHelper
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.util.UUID

/** Explicit same-package read of an existing daemon. No setting or transport is changed here. */
@Composable
internal fun AndroidVpnLockdownCard514() {
    val context = LocalContext.current.applicationContext
    val owner = LocalLifecycleOwner.current
    val activity = LocalActivity.current
    val supported = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q
    var read by remember { mutableStateOf<(() -> Unit)?>(null) }
    var reading by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf<Status?>(null) }
    var settingsUnavailable by remember { mutableStateOf(false) }

    LaunchedEffect(context, owner, supported) {
        if (!supported) return@LaunchedEffect
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            var pending: String? = null
            var timer: Job? = null
            fun invalidate() {
                timer?.cancel()
                timer = null
                pending = null
                reading = false
                status = null
            }
            val receiver = object : BroadcastReceiver() {
                override fun onReceive(context: Context?, intent: Intent?) {
                    when (intent?.getIntExtra("key", 0)) {
                        AppConfig.MSG_MODULE_VPN_LOCKDOWN_RESPONSE -> {
                            val nonce = pending ?: return
                            if (intent.getStringExtra(MessageHelper.EXTRA_REQUEST_ID) != nonce) return
                            val observed = AndroidVpnLockdownEvidence514.decode(intent.getStringExtra("content").orEmpty())
                                ?: return
                            invalidate()
                            status = observed
                            timer = launch {
                                // A short-lived point-in-time receipt, not continuous protection monitoring.
                                delay(15_000)
                                invalidate()
                            }
                        }
                        AppConfig.MSG_STATE_CONNECTING, AppConfig.MSG_STATE_START_FAILURE,
                        AppConfig.MSG_STATE_NOT_RUNNING, AppConfig.MSG_STATE_STOP_SUCCESS,
                        AppConfig.MSG_STATE_START_SUCCESS, AppConfig.MSG_STATE_RUNNING -> invalidate()
                    }
                }
            }
            ContextCompat.registerReceiver(context, receiver, IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY),
                ContextCompat.RECEIVER_NOT_EXPORTED)
            try {
                read = {
                    if (pending == null) {
                        invalidate()
                        val nonce = UUID.randomUUID().toString()
                        pending = nonce
                        reading = true
                        MessageHelper.sendMsg2Service(context, AppConfig.MSG_MODULE_VPN_LOCKDOWN_REQUEST, nonce)
                        timer = launch {
                            delay(2_500)
                            if (pending == nonce) {
                                invalidate()
                                // A stopped daemon cannot reply. Unknown is not "disabled."
                                status = Status.NoReadyOwner
                            }
                        }
                    }
                }
                awaitCancellation()
            } finally {
                read = null
                invalidate()
                context.unregisterReceiver(receiver)
            }
        }
    }

    Text(stringResource(R.string.module_lockdown_title), Modifier.semantics { heading() },
        style = MaterialTheme.typography.titleSmall)
    Text(
        stringResource(if (!supported) R.string.module_lockdown_api else status.label()),
        Modifier.testTag("module-lockdown-status"), style = MaterialTheme.typography.bodyMedium,
    )
    if (supported) TextButton(
        onClick = { read?.invoke() },
        enabled = read != null && !reading,
        modifier = Modifier.testTag("module-lockdown-inspect"),
    ) { Text(stringResource(R.string.module_lockdown_inspect)) }
    TextButton(onClick = {
        val target = activity ?: return@TextButton
        settingsUnavailable = AndroidVpnLockdownPlatform514.openSettingsFromUserAction(target) ==
            AndroidVpnLockdownPlatform514.Handoff.SettingsUnavailable
    }, enabled = activity != null, modifier = Modifier.testTag("module-lockdown-settings")) {
        Text(stringResource(R.string.module_lockdown_open_settings))
    }
    Text(stringResource(if (settingsUnavailable) R.string.module_lockdown_settings_unavailable
        else R.string.module_lockdown_setup), style = MaterialTheme.typography.bodySmall)
}

private fun Status?.label(): Int = when (this) {
    null -> R.string.module_lockdown_not_checked
    Status.ConfirmedOsLockdown -> R.string.module_lockdown_confirmed
    Status.AlwaysOnDisabled -> R.string.module_lockdown_always_on_off
    Status.LockdownDisabled -> R.string.module_lockdown_off
    Status.UnsupportedApi -> R.string.module_lockdown_api
    Status.NotVpnMode -> R.string.module_lockdown_mode
    Status.NoReadyOwner -> R.string.module_lockdown_no_owner
    Status.OwnerChanged -> R.string.module_lockdown_changed
    Status.SystemFlagsUnavailable, Status.SystemFlagsUnstable -> R.string.module_lockdown_flags_unknown
}
