package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.repeatOnLifecycle
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidManagedModules
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidModuleRuntimePolicy
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.FoxAccounts
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.ui.base.BaseComponentActivity
import com.v2ray.ang.ui.compose.AppScaffold
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.appSwitchColors
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.main.AutoConnectionCheckSettings
import com.v2ray.ang.ui.settings.MockLocationPreference
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.withContext

private data class ModuleRow(val module: Module, val key: String, val title: Int, val summary: Int, val icon: Int)
private val trafficModules = listOf(
    ModuleRow(Module.Ads, ConnectionAdBlock.SETTING, R.string.connection_modules_ad_block_title, R.string.connection_modules_ad_block_summary, R.drawable.ic_outline_filter_alt_24),
    ModuleRow(Module.Trackers, ConnectionAdBlock.TRACKERS_SETTING, R.string.connection_modules_trackers_title, R.string.connection_modules_trackers_summary, R.drawable.ic_privacy_24dp),
    ModuleRow(Module.Udp443, ConnectionAdBlock.UDP443_SETTING, R.string.connection_modules_udp443_title, R.string.connection_modules_udp443_summary, R.drawable.ic_sanctions_blocked_24dp),
)
private val checkModule = ModuleRow(Module.PostConnectCheck, AutoConnectionCheckSettings.KEY, R.string.dicode_auto_connection_check, R.string.dicode_auto_connection_check_summary, R.drawable.ic_fab_check)

class ModulesActivity : BaseComponentActivity() {
    private fun savedModules(): AndroidManagedModules.Values =
        AndroidModuleRuntimePolicy.snapshot { MmkvManager.decodeSettingsBool(it, false) }.values

    private fun selectedRouteNote(): ModuleRouteNote {
        // This preference can refer to a future route, not necessarily the current VPN.
        val guid = MmkvManager.getSelectServer()
        val profile = guid?.takeIf { it.isNotBlank() }?.let(MmkvManager::decodeServerConfig)
        val context = when {
            guid.isNullOrBlank() -> ModuleProfileContext.None
            profile == null -> ModuleProfileContext.Unknown
            profile.configType == EConfigType.CUSTOM -> {
                val raw = MmkvManager.decodeServerRaw(guid)
                if (raw.isNullOrBlank()) ModuleProfileContext.Unknown
                else runCatching {
                    if (FoxAccounts.profile(raw) != null) ModuleProfileContext.AppManaged
                    else ModuleProfileContext.Imported
                }.getOrDefault(ModuleProfileContext.Unknown)
            }
            profile.configType == EConfigType.PROXYCHAIN -> ModuleProfileContext.Chain
            else -> ModuleProfileContext.AppManaged
        }
        return routeNote(context, SettingsManager.isRootMode())
    }

    @Composable
    override fun ScreenContent() {
        var saved by remember { mutableStateOf(savedModules()) }
        var compatibility by remember { mutableStateOf(ModuleRouteNote.Unverified) }
        var query by rememberSaveable { mutableStateOf("") }
        var saveFailed by remember { mutableStateOf(false) }
        LaunchedEffect(Unit) {
            lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
                val note = withContext(Dispatchers.IO) { runCatching(::selectedRouteNote).getOrDefault(ModuleRouteNote.Unverified) }
                compatibility = note
                saved = savedModules()
                awaitCancellation()
            }
        }

        fun saveForNextEvent(row: ModuleRow, enabled: Boolean) {
            // A legacy MMKV preference is the sole authority. Never request an implicit reconnect.
            saveFailed = !MmkvManager.encodeSettings(row.key, enabled)
            if (!saveFailed) saved = saved.with(row.module, enabled)
        }

        AppScaffold(topBar = {
            AppTopBar(title = stringResource(R.string.connection_modules_title), onBackClick = { finish() })
        }) { insets ->
            val routing = trafficModules.filter { moduleMatches(query, stringResource(it.title), stringResource(it.summary), it.module.name) }
            val showCheck = moduleMatches(query, stringResource(checkModule.title), stringResource(checkModule.summary), "diagnostics ping")
            val showGps = moduleMatches(query, stringResource(R.string.dicode_mock_gps_title), stringResource(R.string.connection_modules_mock_summary), "GPS")
            Column(
                Modifier.fillMaxSize().padding(insets).verticalScroll(rememberScrollState())
                    .padding(horizontal = 12.dp, vertical = 10.dp),
                verticalArrangement = Arrangement.spacedBy(10.dp),
            ) {
                OutlinedTextField(
                    value = query,
                    onValueChange = { query = it.take(120) },
                    modifier = Modifier.fillMaxWidth().testTag("modules-search"),
                    label = { Text(stringResource(R.string.module_manager_search)) },
                    leadingIcon = { Icon(painterResource(R.drawable.ic_search_24dp), contentDescription = null) },
                    trailingIcon = if (query.isNotEmpty()) {
                        { TextButton(onClick = { query = "" }) { Text(stringResource(R.string.module_manager_clear)) } }
                    } else null,
                    singleLine = true,
                )
                ModuleCard {
                    Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        ModuleHeading(stringResource(R.string.module_manager_live_title))
                        Text(stringResource(R.string.module_manager_live_unknown), style = MaterialTheme.typography.bodyMedium)
                        Text(stringResource(compatibility.noteRes()), style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                }
                if (saveFailed) {
                    Text(stringResource(R.string.connection_modules_save_failed), color = MaterialTheme.colorScheme.error)
                }
                if (routing.isNotEmpty()) {
                    ModuleHeading(stringResource(R.string.module_manager_filtering))
                    routing.forEach { row -> ModuleSwitchCard(row, saved.get(row.module), R.string.module_manager_next_connection) { saveForNextEvent(row, it) } }
                }
                if (showCheck) {
                    ModuleHeading(stringResource(R.string.module_manager_diagnostics))
                    ModuleSwitchCard(checkModule, saved.get(checkModule.module), R.string.module_manager_next_ready) { saveForNextEvent(checkModule, it) }
                }
                if (showGps) {
                    ModuleHeading(stringResource(R.string.module_manager_tools))
                    ModuleCard {
                        MockLocationPreference(
                            icon = painterResource(R.drawable.ic_module_location_24dp),
                            summary = stringResource(R.string.connection_modules_mock_summary),
                        )
                    }
                }
                if (routing.isEmpty() && !showCheck && !showGps) Text(stringResource(R.string.module_manager_empty))
            }
        }
    }
}

private fun ModuleRouteNote.noteRes(): Int = when (this) {
    ModuleRouteNote.Unverified -> R.string.module_manager_profile_unknown
    ModuleRouteNote.SelectProfile -> R.string.module_manager_no_profile
    ModuleRouteNote.ImportReadOnly -> R.string.module_manager_raw_readonly
    ModuleRouteNote.ManagedNeedsVerification -> R.string.module_manager_managed_unknown
    ModuleRouteNote.ChainNeedsVerification -> R.string.module_manager_chain_unknown
    ModuleRouteNote.RootLegacy -> R.string.module_manager_root_legacy
}

@Composable
private fun ModuleHeading(text: String) {
    Text(text, style = MaterialTheme.typography.titleSmall, modifier = Modifier.semantics { heading() })
}

@Composable
private fun ModuleSwitchCard(row: ModuleRow, checked: Boolean, timing: Int, onChange: (Boolean) -> Unit) {
    val glass = LocalGlassAppearance.current
    val savedLabel = stringResource(if (checked) R.string.module_manager_saved_on else R.string.module_manager_saved_off)
    ModuleCard {
        Row(
            Modifier.fillMaxWidth().testTag("modules-switch-${row.module.name}")
                .toggleable(checked, role = Role.Switch, onValueChange = onChange)
                .semantics { stateDescription = savedLabel }
                .padding(horizontal = 12.dp, vertical = 10.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Icon(painterResource(row.icon), contentDescription = null, modifier = Modifier.size(20.dp))
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                Text(stringResource(row.title), style = MaterialTheme.typography.titleMedium)
                Text(stringResource(row.summary), style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant)
                Text(savedLabel + " · " + stringResource(timing), style = MaterialTheme.typography.labelMedium)
            }
            Switch(checked = checked, onCheckedChange = null, colors = appSwitchColors(SwitchDefaults.colors()))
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
