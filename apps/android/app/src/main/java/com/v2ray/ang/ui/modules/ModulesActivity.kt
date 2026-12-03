package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.base.BaseComponentActivity
import com.v2ray.ang.ui.compose.AppScaffold
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.SettingsSwitchItem
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.main.AutoConnectionCheckSettings
import com.v2ray.ang.ui.settings.MockLocationPreference

class ModulesActivity : BaseComponentActivity() {
    @Composable
    override fun ScreenContent() {
        var adBlock by remember { mutableStateOf(MmkvManager.decodeSettingsBool(ConnectionAdBlock.SETTING, false)) }
        var trackers by remember { mutableStateOf(MmkvManager.decodeSettingsBool(ConnectionAdBlock.TRACKERS_SETTING, false)) }
        var udp443 by remember { mutableStateOf(MmkvManager.decodeSettingsBool(ConnectionAdBlock.UDP443_SETTING, false)) }
        var autoCheck by remember { mutableStateOf(MmkvManager.decodeSettingsBool(AutoConnectionCheckSettings.KEY, false)) }
        var saveFailed by remember { mutableStateOf(false) }
        fun saveForNextConnection(key: String, enabled: Boolean, update: (Boolean) -> Unit) {
            // The common settings wrapper asks MainActivity to restart a running VPN on resume.
            // These controls only save the preference; the user decides when to reconnect.
            saveFailed = !MmkvManager.encodeSettings(key, enabled)
            if (!saveFailed) update(enabled)
        }

        AppScaffold(topBar = {
            AppTopBar(title = stringResource(R.string.connection_modules_title), onBackClick = { finish() })
        }) { insets ->
            Column(
                Modifier.fillMaxSize().padding(insets)
                    .verticalScroll(rememberScrollState()).padding(horizontal = 12.dp, vertical = 10.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                Text(
                    text = stringResource(R.string.connection_modules_intro),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(horizontal = 4.dp, vertical = 4.dp),
                )
                if (saveFailed) {
                    Text(
                        text = stringResource(R.string.connection_modules_save_failed),
                        color = MaterialTheme.colorScheme.error,
                        style = MaterialTheme.typography.bodyMedium,
                    )
                }
                ModuleCard {
                    SettingsSwitchItem(
                        icon = painterResource(R.drawable.ic_outline_filter_alt_24),
                        title = stringResource(R.string.connection_modules_ad_block_title),
                        summary = stringResource(R.string.connection_modules_ad_block_summary),
                        checked = adBlock,
                        onCheckedChange = { value -> saveForNextConnection(ConnectionAdBlock.SETTING, value) { adBlock = it } },
                    )
                }
                ModuleCard {
                    SettingsSwitchItem(
                        icon = painterResource(R.drawable.ic_fab_check),
                        title = stringResource(R.string.dicode_auto_connection_check),
                        summary = stringResource(R.string.dicode_auto_connection_check_summary),
                        checked = autoCheck,
                        onCheckedChange = { value -> saveForNextConnection(AutoConnectionCheckSettings.KEY, value) { autoCheck = it } },
                    )
                }
                ModuleCard {
                    SettingsSwitchItem(
                        icon = painterResource(R.drawable.ic_privacy_24dp),
                        title = stringResource(R.string.connection_modules_trackers_title),
                        summary = stringResource(R.string.connection_modules_trackers_summary),
                        checked = trackers,
                        onCheckedChange = { value -> saveForNextConnection(ConnectionAdBlock.TRACKERS_SETTING, value) { trackers = it } },
                    )
                }
                ModuleCard {
                    SettingsSwitchItem(
                        icon = painterResource(R.drawable.ic_sanctions_blocked_24dp),
                        title = stringResource(R.string.connection_modules_udp443_title),
                        summary = stringResource(R.string.connection_modules_udp443_summary),
                        checked = udp443,
                        onCheckedChange = { value -> saveForNextConnection(ConnectionAdBlock.UDP443_SETTING, value) { udp443 = it } },
                    )
                }
                ModuleCard {
                    MockLocationPreference(
                        icon = painterResource(R.drawable.ic_module_location_24dp),
                        summary = stringResource(R.string.connection_modules_mock_summary),
                    )
                }
            }
        }
    }
}

@Composable
private fun ModuleCard(content: @Composable () -> Unit) {
    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier.fillMaxWidth().then(if (glass) Modifier.glassPanel() else Modifier),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
        content = content,
    )
}
