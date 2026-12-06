package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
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
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.handler.MmkvManager
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.withContext

/** A read-only shortcut to the existing VPN setting; does not parse routes or query the daemon. */
@Composable
internal fun AndroidLanSettingsCard514(openSettings: () -> Unit) {
    val owner = LocalLifecycleOwner.current
    var mode by remember { mutableStateOf<String?>(null) }
    LaunchedEffect(owner) {
        owner.lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
            mode = withContext(Dispatchers.IO) {
                MmkvManager.decodeSettingsString(AppConfig.PREF_VPN_BYPASS_LAN, AppConfig.DEFAULT_VPN_BYPASS_LAN)
            }
            awaitCancellation()
        }
    }
    val values = stringArrayResource(R.array.vpn_bypass_lan_value)
    val entries = stringArrayResource(R.array.vpn_bypass_lan)
    val selection = entries.getOrNull(values.indexOf(mode))
    Column(Modifier.fillMaxWidth().padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Text(stringResource(R.string.title_pref_vpn_bypass_lan), Modifier.semantics { heading() },
            style = MaterialTheme.typography.titleMedium)
        Text(stringResource(R.string.module_lan_settings_summary), style = MaterialTheme.typography.bodyMedium)
        if (selection != null) {
            Text(stringResource(R.string.module_lan_saved_preference, selection),
                Modifier.testTag("module-lan-vpn-preference"), style = MaterialTheme.typography.bodySmall)
        }
        TextButton(onClick = openSettings, modifier = Modifier.testTag("module-open-lan-settings")) {
            Text(stringResource(R.string.title_vpn_settings))
        }
    }
}
