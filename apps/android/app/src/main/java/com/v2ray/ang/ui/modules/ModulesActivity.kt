package com.v2ray.ang.ui.modules

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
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
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Snapshot
import com.v2ray.ang.core.AndroidSmartEnginePlanner
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.ui.base.BaseComponentActivity
import com.v2ray.ang.ui.compose.AppScaffold
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.appSwitchColors
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.settings.MockLocationPreference
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.withContext
import kotlinx.coroutines.launch

private data class ModuleRow(val module: Module, val title: Int, val summary: Int, val icon: Int)
private val trafficModules = listOf(
    ModuleRow(Module.Ads, R.string.connection_modules_ad_block_title, R.string.connection_modules_ad_block_summary, R.drawable.ic_outline_filter_alt_24),
    ModuleRow(Module.Trackers, R.string.connection_modules_trackers_title, R.string.connection_modules_trackers_summary, R.drawable.ic_privacy_24dp),
    ModuleRow(Module.Udp443, R.string.connection_modules_udp443_title, R.string.connection_modules_udp443_summary, R.drawable.ic_sanctions_blocked_24dp),
)
private val checkModule = ModuleRow(Module.PostConnectCheck, R.string.dicode_auto_connection_check, R.string.dicode_auto_connection_check_summary, R.drawable.ic_fab_check)

class ModulesActivity : BaseComponentActivity() {
    private fun selectedRouteNote(): ModuleRouteNote {
        // This preference can refer to a future route, not necessarily the current VPN.
        val guid = MmkvManager.getSelectServer()
        val profile = guid?.takeIf { it.isNotBlank() }?.let(MmkvManager::decodeServerConfig)
        val context = when {
            guid.isNullOrBlank() -> ModuleProfileContext.None
            profile == null -> ModuleProfileContext.Unknown
            profile.configType == EConfigType.CUSTOM -> {
                val raw = MmkvManager.decodeServerRaw(guid)
                if (raw.isNullOrBlank()) ModuleProfileContext.Unknown else ModuleProfileContext.Imported
            }
            profile.configType == EConfigType.PROXYCHAIN -> ModuleProfileContext.Chain
            else -> ModuleProfileContext.AppManaged
        }
        return routeNote(context, SettingsManager.isRootMode())
    }

    @Composable
    override fun ScreenContent() {
        var snapshot by remember { mutableStateOf<ModulePreferenceRecord?>(null) }
        val saved = snapshot?.values
        val uiScope = rememberCoroutineScope()
        var saving by remember { mutableStateOf(false) }
        var undo by remember { mutableStateOf<Pair<ModulePreferenceRecord, ModulePreferenceRecord>?>(null) }
        var compatibility by remember { mutableStateOf(ModuleRouteNote.Unverified) }
        var smartProfile by rememberSaveable { mutableStateOf(Profile.Custom) }
        var query by rememberSaveable { mutableStateOf("") }
        var saveFailed by remember { mutableStateOf(false) }
        LaunchedEffect(Unit) {
            lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
                val note = withContext(Dispatchers.IO) { runCatching(::selectedRouteNote).getOrDefault(ModuleRouteNote.Unverified) }
                compatibility = note
                snapshot = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                awaitCancellation()
            }
        }

        fun saveForNextEvent(row: ModuleRow, enabled: Boolean) {
            val expected = snapshot ?: return
            if (saving) return
            saving = true
            uiScope.launch {
                try {
                    val updated = withContext(Dispatchers.IO) {
                        MmkvManager.updateModulePreferences(mapOf(row.module to enabled), expected)
                    }
                    saveFailed = updated == null
                    undo = updated?.takeIf { it != expected }?.let { expected to it }
                    snapshot = updated ?: withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                } finally {
                    saving = false
                }
            }
        }

        fun undoLastChange() {
            val (previous, committed) = undo ?: return
            if (saving) return
            undo = null
            saving = true
            uiScope.launch {
                try {
                    val restored = withContext(Dispatchers.IO) { MmkvManager.undoModulePreferences(previous, committed) }
                    saveFailed = restored == null
                    snapshot = restored ?: withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                } finally {
                    saving = false
                }
            }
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
                    }
                }
                if (query.isBlank()) {
                    SmartEnginePreview(smartProfile, snapshot) { smartProfile = it }
                }
                if (snapshot == null) {
                    Text(stringResource(R.string.connection_modules_unavailable), color = MaterialTheme.colorScheme.error,
                        modifier = Modifier.testTag("modules-store-unavailable"))
                    TextButton(onClick = {
                        if (!saving) {
                            saving = true
                            uiScope.launch {
                                try {
                                    snapshot = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                                } finally { saving = false }
                            }
                        }
                    }, enabled = !saving) { Text(stringResource(R.string.connection_modules_retry)) }
                } else if (saveFailed) {
                    Text(stringResource(R.string.connection_modules_save_failed), color = MaterialTheme.colorScheme.error)
                }
                if (undo?.second == snapshot && snapshot != null) {
                    TextButton(onClick = ::undoLastChange, enabled = !saving, modifier = Modifier.testTag("modules-undo")) {
                        Text(stringResource(R.string.module_manager_undo_preference))
                    }
                }
                if (routing.isNotEmpty() && saved != null) {
                    Column(
                        Modifier.fillMaxWidth().testTag("modules-traffic-filters"),
                        verticalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                            ModuleHeading(stringResource(R.string.module_manager_filtering))
                            Text(
                                stringResource(compatibility.noteRes()),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.testTag("modules-filter-compatibility"),
                            )
                        }
                        routing.forEach { row -> ModuleSwitchCard(row, saved.get(row.module), R.string.module_manager_next_connection, !saving) { saveForNextEvent(row, it) } }
                    }
                }
                if (showCheck && saved != null) {
                    ModuleHeading(stringResource(R.string.module_manager_diagnostics))
                    ModuleSwitchCard(checkModule, saved.get(checkModule.module), R.string.module_manager_next_ready, !saving) { saveForNextEvent(checkModule, it) }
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

private fun Profile.labelRes(): Int = when (this) {
    Profile.Performance -> R.string.smart_preview_performance
    Profile.Balanced -> R.string.smart_preview_balanced
    Profile.Security -> R.string.smart_preview_security
    Profile.Stability -> R.string.smart_preview_stability
    Profile.Custom -> R.string.smart_preview_custom
}

@Composable
private fun SmartEnginePreview(
    profile: Profile,
    record: ModulePreferenceRecord?,
    onProfile: (Profile) -> Unit,
) {
    // A selected profile is not immutable runtime capability evidence. Do not offer Apply
    // without an atomic store + route admission; this preview never opens or changes a route.
    val baseline = remember(record) { record?.let { Snapshot(it.revision, it.values) } }
    val proposal = remember(profile, baseline) { AndroidSmartEnginePlanner.preview(profile, baseline, null) }
    ModuleCard {
        Column(
            Modifier.fillMaxWidth().padding(14.dp).testTag("smart-preview"),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            ModuleHeading(stringResource(R.string.smart_preview_title))
            Text(stringResource(R.string.smart_preview_read_only), style = MaterialTheme.typography.bodyMedium)
            Column(Modifier.fillMaxWidth().selectableGroup()) {
                Profile.entries.forEach { option ->
                    val selected = option == profile
                    Row(
                        Modifier.fillMaxWidth().heightIn(min = 48.dp)
                            .testTag("smart-profile-${option.name}")
                            .selectable(selected, role = Role.RadioButton, onClick = { onProfile(option) }),
                        verticalAlignment = Alignment.CenterVertically,
                        horizontalArrangement = Arrangement.spacedBy(10.dp),
                    ) {
                        RadioButton(selected = selected, onClick = null)
                        Text(stringResource(option.labelRes()), style = MaterialTheme.typography.bodyMedium)
                    }
                }
            }
            if (profile == Profile.Custom) {
                Text(stringResource(R.string.smart_preview_custom_hint), style = MaterialTheme.typography.bodySmall)
            }
            proposal.rows.forEach { row ->
                val module = (trafficModules + checkModule).first { it.module == row.module }
                val requested = when (row.requested) {
                    true -> R.string.smart_preview_target_on
                    false -> R.string.smart_preview_target_off
                    null -> R.string.smart_preview_target_unchanged
                }
                val saved = when (row.saved) {
                    true -> R.string.module_manager_saved_on
                    false -> R.string.module_manager_saved_off
                    null -> R.string.smart_preview_saved_unknown
                }
                Column(Modifier.fillMaxWidth().testTag("smart-row-${row.module.name}")) {
                    Text(stringResource(module.title), style = MaterialTheme.typography.labelLarge)
                    Text(
                        stringResource(R.string.smart_preview_comparison, stringResource(saved), stringResource(requested)),
                        style = MaterialTheme.typography.bodySmall,
                        modifier = Modifier.testTag("smart-comparison-${row.module.name}"),
                    )
                }
            }
        }
    }
}

@Composable
private fun ModuleHeading(text: String) {
    Text(text, style = MaterialTheme.typography.titleSmall, modifier = Modifier.semantics { heading() })
}

@Composable
private fun ModuleSwitchCard(row: ModuleRow, checked: Boolean, timing: Int, enabled: Boolean, onChange: (Boolean) -> Unit) {
    val glass = LocalGlassAppearance.current
    val savedLabel = stringResource(if (checked) R.string.module_manager_saved_on else R.string.module_manager_saved_off)
    ModuleCard {
        Row(
            Modifier.fillMaxWidth().testTag("modules-switch-${row.module.name}")
                .toggleable(checked, enabled = enabled, role = Role.Switch, onValueChange = onChange)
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
            Switch(checked = checked, onCheckedChange = null, enabled = enabled, colors = appSwitchColors(SwitchDefaults.colors()))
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
