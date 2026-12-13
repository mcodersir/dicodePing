package com.v2ray.ang.ui.modules

import androidx.compose.foundation.horizontalScroll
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
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.Snapshot
import com.v2ray.ang.core.AndroidSmartEnginePlanner
import com.v2ray.ang.core.AndroidSmartRoutePolicy
import com.v2ray.ang.core.AndroidSmartRuntime514
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.LauncherManager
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
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.coroutines.launch

private data class ModuleRow(val module: Module, val title: Int, val summary: Int, val icon: Int)
private data class ExtraModuleRow(val key: String, val tag: String, val title: Int, val summary: Int, val icon: Int, val category: String)
private val trafficModules = listOf(
    ModuleRow(Module.Ads, R.string.connection_modules_ad_block_title, R.string.connection_modules_ad_block_summary, R.drawable.ic_outline_filter_alt_24),
    ModuleRow(Module.Trackers, R.string.connection_modules_trackers_title, R.string.connection_modules_trackers_summary, R.drawable.ic_privacy_24dp),
    ModuleRow(Module.Udp443, R.string.connection_modules_udp443_title, R.string.connection_modules_udp443_summary, R.drawable.ic_sanctions_blocked_24dp),
)
private val extraSecurityModules = listOf(
    ExtraModuleRow(ConnectionAdBlock.THREAT_SETTING, "ThreatProtection", R.string.connection_modules_threat_title, R.string.connection_modules_threat_summary, R.drawable.ic_privacy_24dp, "security"),
    ExtraModuleRow(ConnectionAdBlock.IPV6_GUARD_SETTING, "Ipv6Guard", R.string.connection_modules_ipv6_guard_title, R.string.connection_modules_ipv6_guard_summary, R.drawable.ic_sanctions_blocked_24dp, "security"),
)
private val extraConnectionModules = listOf(
    ExtraModuleRow(ConnectionAdBlock.IRAN_ROUTING_SETTING, "IranRouting", R.string.connection_modules_iran_routing_title, R.string.connection_modules_iran_routing_summary, R.drawable.ic_routing_24dp, "connection"),
    ExtraModuleRow(ConnectionAdBlock.LAN_ACCESS_SETTING, "LanAccess", R.string.connection_modules_lan_access_title, R.string.connection_modules_lan_access_summary, R.drawable.ic_settings_24dp, "connection"),
)
private val checkModule = ModuleRow(Module.PostConnectCheck, R.string.dicode_auto_connection_check, R.string.dicode_auto_connection_check_summary, R.drawable.ic_fab_check)

class ModulesActivity : BaseComponentActivity() {
    companion object {
        const val EXTRA_OPEN_CORE_UPDATES = "open_core_updates"
    }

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
            profile.configType == EConfigType.PROXYCHAIN || profile.configType == EConfigType.POLICYGROUP -> ModuleProfileContext.Chain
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
        val openCoreUpdates = remember { intent?.getBooleanExtra(EXTRA_OPEN_CORE_UPDATES, false) == true }
        var smartProfile by rememberSaveable { mutableStateOf(Profile.Custom) }
        var query by rememberSaveable { mutableStateOf("") }
        var category by rememberSaveable { mutableStateOf(if (openCoreUpdates) "updates" else "all") }
        var extraStates by remember {
            mutableStateOf(
                (extraSecurityModules + extraConnectionModules).associate { row ->
                    row.key to MmkvManager.decodeSettingsBool(row.key, false)
                }
            )
        }
        var saveFailed by remember { mutableStateOf(false) }
        var smartState by remember { mutableStateOf<AndroidSmartRuntime514.State?>(null) }
        var smartReview by remember { mutableStateOf<AndroidSmartRoutePolicy.Review?>(null) }
        var smartRemoval by remember { mutableStateOf<AndroidSmartRoutePolicy.RemovalReview?>(null) }
        var smartUndo by remember { mutableStateOf<AndroidSmartRoutePolicy.Saved?>(null) }
        var smartMessage by remember { mutableStateOf<Int?>(null) }

        suspend fun refreshSmart() {
            smartState = withContext(Dispatchers.IO) { AndroidSmartRuntime514.read(this@ModulesActivity) }
        }

        fun commitSmart(review: AndroidSmartRoutePolicy.Review) {
            if (saving) return
            smartReview = null
            saving = true
            uiScope.launch {
                try {
                    val updated = withContext(Dispatchers.IO) {
                        val coroutine = currentCoroutineContext()
                        AndroidSmartRuntime514.apply(this@ModulesActivity, review, coroutine::ensureActive)
                    }
                    smartUndo = updated
                    smartMessage = if (updated != null) R.string.smart_apply_saved else R.string.smart_apply_stale
                    if (updated != null) LauncherManager.restartService(this@ModulesActivity)
                    refreshSmart()
                } finally {
                    saving = false
                }
            }
        }

        fun removeSmart(review: AndroidSmartRoutePolicy.RemovalReview) {
            if (saving) return
            smartRemoval = null
            saving = true
            uiScope.launch {
                try {
                    val removed = withContext(Dispatchers.IO) {
                        val coroutine = currentCoroutineContext()
                        AndroidSmartRuntime514.remove(this@ModulesActivity, review, coroutine::ensureActive)
                    }
                    if (removed) smartUndo = null
                    smartMessage = if (removed) R.string.smart_route_removal_done else R.string.smart_apply_stale
                    if (removed) LauncherManager.restartService(this@ModulesActivity)
                    refreshSmart()
                } finally {
                    saving = false
                }
            }
        }

        fun undoSmart(saved: AndroidSmartRoutePolicy.Saved) {
            if (saving) return
            saving = true
            uiScope.launch {
                try {
                    val restored = withContext(Dispatchers.IO) {
                        val coroutine = currentCoroutineContext()
                        AndroidSmartRuntime514.undo(saved, coroutine::ensureActive)
                    }
                    smartUndo = null
                    smartMessage = if (restored) R.string.smart_apply_undone else R.string.smart_apply_stale
                    if (restored) LauncherManager.restartService(this@ModulesActivity)
                    refreshSmart()
                } finally {
                    saving = false
                }
            }
        }

        LaunchedEffect(Unit) {
            lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) {
                val note = withContext(Dispatchers.IO) { runCatching(::selectedRouteNote).getOrDefault(ModuleRouteNote.Unverified) }
                compatibility = note
                snapshot = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                refreshSmart()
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
                    smartUndo = null
                    if (updated != null && row.module != Module.PostConnectCheck) {
                        LauncherManager.restartService(this@ModulesActivity)
                    }
                    refreshSmart()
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
                    smartUndo = null
                    if (restored != null) LauncherManager.restartService(this@ModulesActivity)
                    refreshSmart()
                } finally {
                    saving = false
                }
            }
        }

        smartReview?.let { review ->
            AlertDialog(
                onDismissRequest = { smartReview = null },
                title = { Text(stringResource(R.string.smart_apply_review_title)) },
                text = {
                    Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
                        Text(stringResource(R.string.smart_apply_local_only))
                        AndroidSmartRoutePolicy.proposal(review).rows.filter { it.eligibleChange != null }.forEach { row ->
                            val module = (trafficModules + checkModule).first { it.module == row.module }
                            val state = if (row.eligibleChange == true) R.string.smart_preview_target_on else R.string.smart_preview_target_off
                            Text(stringResource(R.string.smart_apply_detail, stringResource(module.title), stringResource(state)))
                            if (row.module == Module.PostConnectCheck && row.eligibleChange == true) {
                                Text(stringResource(checkModule.summary), style = MaterialTheme.typography.bodySmall)
                            }
                        }
                    }
                },
                confirmButton = {
                    TextButton(onClick = { commitSmart(review) }, modifier = Modifier.testTag("smart-confirm")) {
                        Text(stringResource(R.string.smart_apply_button))
                    }
                },
                dismissButton = {
                    TextButton(onClick = { smartReview = null }, modifier = Modifier.testTag("smart-cancel")) {
                        Text(stringResource(android.R.string.cancel))
                    }
                },
            )
        }

        smartRemoval?.let { review ->
            AlertDialog(
                onDismissRequest = { smartRemoval = null },
                title = { Text(stringResource(R.string.smart_route_removal_title)) },
                text = { Text(stringResource(R.string.smart_route_removal_details)) },
                confirmButton = {
                    TextButton(onClick = { removeSmart(review) }, modifier = Modifier.testTag("smart-remove-confirm")) {
                        Text(stringResource(R.string.smart_route_removal_action))
                    }
                },
                dismissButton = {
                    TextButton(onClick = { smartRemoval = null }, modifier = Modifier.testTag("smart-remove-cancel")) {
                        Text(stringResource(android.R.string.cancel))
                    }
                },
            )
        }

        AppScaffold(topBar = {
            AppTopBar(title = stringResource(R.string.connection_modules_title), onBackClick = { finish() })
        }) { insets ->
            val inAllOr = { target: String -> category == "all" || category == target }
            val routing = trafficModules.filter {
                val modCat = if (it.module == Module.Udp443) "connection" else "security"
                (inAllOr(modCat) || inAllOr("security") && it.module != Module.Udp443) &&
                    moduleMatches(query, stringResource(it.title), stringResource(it.summary), it.module.name)
            }
            val secExtra = if (inAllOr("security")) {
                extraSecurityModules.filter { moduleMatches(query, stringResource(it.title), stringResource(it.summary), it.tag) }
            } else emptyList()
            val connExtra = if (inAllOr("connection")) {
                extraConnectionModules.filter { moduleMatches(query, stringResource(it.title), stringResource(it.summary), it.tag) }
            } else emptyList()
            val showCheck = inAllOr("connection") && moduleMatches(query, stringResource(checkModule.title), stringResource(checkModule.summary), "diagnostics ping")
            val showSmart = query.isBlank() && inAllOr("smart")
            val showUpdates = inAllOr("updates") && moduleMatches(
                query,
                stringResource(R.string.core_store_title),
                stringResource(R.string.core_store_summary),
                "geoip geosite iran xray sing-box aether usque core updates rules",
            )
            val showReport = inAllOr("tools") && moduleMatches(query, stringResource(R.string.module_connection_report_title),
                stringResource(R.string.module_connection_report_summary), "diagnostics report export")
            val showJson = inAllOr("tools") && moduleMatches(query, stringResource(R.string.module_json_title),
                stringResource(R.string.module_json_scope), "JSON config structure Xray sing-box validator")
            val showGps = inAllOr("tools") && moduleMatches(query, stringResource(R.string.dicode_mock_gps_title), stringResource(R.string.connection_modules_mock_summary), "GPS")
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
                Row(
                    Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    listOf(
                        "all" to R.string.module_cat_all,
                        "updates" to R.string.module_cat_updates,
                        "security" to R.string.module_cat_security,
                        "connection" to R.string.module_cat_connection,
                        "smart" to R.string.module_cat_smart,
                        "tools" to R.string.module_cat_diagnostics,
                    ).forEach { (key, labelRes) ->
                        FilterChip(
                            selected = category == key,
                            onClick = { category = key },
                            label = { Text(stringResource(labelRes), maxLines = 1) },
                            modifier = Modifier.testTag("modules-cat-$key"),
                        )
                    }
                }
                AndroidModuleRuntimeStatusCard514()
                if (showUpdates) {
                    ModuleHeading(stringResource(R.string.module_cat_updates))
                    CoreUpdatesSection(autoCheckRemote = openCoreUpdates || category == "updates")
                }
                if (showSmart) {
                    ModuleHeading(stringResource(R.string.module_cat_smart))
                    SmartEnginePreview(smartProfile, snapshot, smartState, !saving,
                        onApply = { smartReview = it }, onRemove = { smartRemoval = it }, onProfile = { smartProfile = it })
                    smartMessage?.let { Text(stringResource(it), modifier = Modifier.testTag("smart-apply-status")) }
                    AndroidModuleCheckpointCard514(snapshot, !saving) { restored ->
                        snapshot = restored
                        undo = null
                        smartUndo = null
                        smartMessage = null
                        uiScope.launch { refreshSmart() }
                    }
                    smartUndo?.let { last ->
                        TextButton(onClick = { undoSmart(last) }, enabled = !saving,
                            modifier = Modifier.testTag("smart-undo")) {
                            Text(stringResource(R.string.module_manager_undo_preference))
                        }
                    }
                }
                if (query.isBlank() && inAllOr("security")) {
                    AndroidModuleDomainExceptionsCard514(!saving)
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
                if ((routing.isNotEmpty() && saved != null) || secExtra.isNotEmpty()) {
                    Column(
                        Modifier.fillMaxWidth().testTag("modules-traffic-filters"),
                        verticalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                            ModuleHeading(stringResource(R.string.module_cat_security))
                            Text(
                                stringResource(compatibility.noteRes()),
                                style = MaterialTheme.typography.bodySmall,
                                color = MaterialTheme.colorScheme.onSurfaceVariant,
                                modifier = Modifier.testTag("modules-filter-compatibility"),
                            )
                        }
                        if (saved != null) {
                            routing.forEach { row -> ModuleSwitchCard(row, saved.get(row.module), R.string.module_manager_next_connection, !saving) { saveForNextEvent(row, it) } }
                        }
                        secExtra.forEach { row ->
                            ExtraModuleSwitchCard(row, extraStates[row.key] == true, !saving) { enabled ->
                                MmkvManager.encodeSettings(row.key, enabled)
                                extraStates = extraStates + (row.key to enabled)
                                LauncherManager.restartService(this@ModulesActivity)
                            }
                        }
                    }
                }
                if ((showCheck && saved != null) || connExtra.isNotEmpty() || inAllOr("connection")) {
                    ModuleHeading(stringResource(R.string.module_cat_connection))
                    if (inAllOr("connection") && moduleMatches(
                            query,
                            stringResource(R.string.entry_wizard_title),
                            stringResource(R.string.entry_wizard_subtitle),
                            "warp masque gool nat64 psiphon fox entry wizard",
                        )
                    ) {
                        EntrySetupWizardCard()
                    }
                    if (inAllOr("connection") && moduleMatches(
                            query,
                            stringResource(R.string.split_routing_card_title),
                            stringResource(R.string.split_routing_apps_all_summary),
                            "bypass proxy apps sites domain split routing",
                        )
                    ) {
                        SplitRoutingQuickCard()
                    }
                    if (showCheck && saved != null) {
                        ModuleSwitchCard(checkModule, saved.get(checkModule.module), R.string.module_manager_next_ready, !saving) { saveForNextEvent(checkModule, it) }
                    }
                    connExtra.forEach { row ->
                        ExtraModuleSwitchCard(row, extraStates[row.key] == true, !saving) { enabled ->
                            MmkvManager.encodeSettings(row.key, enabled)
                            extraStates = extraStates + (row.key to enabled)
                            LauncherManager.restartService(this@ModulesActivity)
                        }
                    }
                }
                if (showReport || showJson || showGps) {
                    ModuleHeading(stringResource(R.string.module_cat_diagnostics))
                }
                if (showReport) {
                    ModuleCard { ModuleConnectionReport514() }
                }
                if (showJson) {
                    ModuleCard { AndroidModuleJsonStructure514() }
                }
                if (showGps) {
                    ModuleCard {
                        MockLocationPreference(
                            icon = painterResource(R.drawable.ic_module_location_24dp),
                            summary = stringResource(R.string.connection_modules_mock_summary),
                        )
                    }
                }
                if (routing.isEmpty() && secExtra.isEmpty() && connExtra.isEmpty() && !showCheck && !showSmart && !showUpdates && !showGps && !showReport && !showJson) {
                    Text(stringResource(R.string.module_manager_empty))
                }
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
    smartState: AndroidSmartRuntime514.State?,
    enabled: Boolean,
    onApply: (AndroidSmartRoutePolicy.Review) -> Unit,
    onRemove: (AndroidSmartRoutePolicy.RemovalReview) -> Unit,
    onProfile: (Profile) -> Unit,
) {
    val baseline = remember(record) { record?.let { Snapshot(it.revision, it.values) } }
    val ready = smartState as? AndroidSmartRuntime514.State.Ready
    val review = ready?.review(profile)
    val removal = ready?.reviewRemoval()
    val proposal = remember(profile, baseline, review) {
        review?.let(AndroidSmartRoutePolicy::proposal) ?: AndroidSmartEnginePlanner.preview(profile, baseline, null)
    }
    ModuleCard {
        Column(
            Modifier.fillMaxWidth().padding(14.dp).testTag("smart-preview"),
            verticalArrangement = Arrangement.spacedBy(6.dp),
        ) {
            ModuleHeading(stringResource(R.string.smart_preview_title))
            val reason = (smartState as? AndroidSmartRuntime514.State.Unavailable)?.reason
            Text(stringResource(reason?.smartRes() ?: if (review == null) R.string.smart_apply_loading else R.string.smart_apply_local_only),
                style = MaterialTheme.typography.bodyMedium)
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
                val exclusion = when {
                    row.requested == null -> null
                    reason != null -> reason.smartRes()
                    review == null -> R.string.smart_apply_loading
                    row.saved == null -> R.string.connection_modules_unavailable
                    else -> row.capability.smartExclusionRes()
                }
                val requested = when {
                    exclusion != null -> R.string.smart_preview_target_unavailable
                    row.eligibleChange == true -> R.string.smart_preview_target_on
                    row.eligibleChange == false -> R.string.smart_preview_target_off
                    else -> R.string.smart_preview_target_unchanged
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
                    if (exclusion != null) {
                        Text(stringResource(exclusion), style = MaterialTheme.typography.bodySmall,
                            modifier = Modifier.testTag("smart-exclusion-${row.module.name}"))
                    }
                }
            }
            if (review != null && proposal.rows.any { it.eligibleChange != null }) {
                TextButton(onClick = { onApply(review) }, enabled = enabled, modifier = Modifier.testTag("smart-apply")) {
                    Text(stringResource(R.string.smart_apply_button))
                }
            }
            if (removal != null) {
                TextButton(onClick = { onRemove(removal) }, enabled = enabled, modifier = Modifier.testTag("smart-remove")) {
                    Text(stringResource(R.string.smart_route_removal_action))
                }
            }
        }
    }
}

private fun Outcome?.smartExclusionRes(): Int? = when (this) {
    Outcome.NextConnection, Outcome.NextReadyEvent, Outcome.Unchanged -> null
    Outcome.ReadOnlyConfiguration -> R.string.module_manager_raw_readonly
    Outcome.UnsupportedMode -> R.string.smart_apply_unsupported_mode
    Outcome.UnsupportedPath -> R.string.smart_apply_additional_core
    Outcome.BlockRouteUnavailable -> R.string.smart_apply_invalid_route
    Outcome.DiagnosticPathUnavailable -> R.string.smart_apply_diagnostic_unavailable
    Outcome.AlreadyEnforced -> R.string.module_runtime_mandatory
    Outcome.GraphConstraint -> R.string.smart_preview_graph_constraint
    null -> R.string.module_manager_profile_unknown
}

private fun AndroidSmartRuntime514.Reason.smartRes(): Int = when (this) {
    AndroidSmartRuntime514.Reason.NoSelection -> R.string.module_manager_no_profile
    AndroidSmartRuntime514.Reason.UnknownSelection -> R.string.module_manager_profile_unknown
    AndroidSmartRuntime514.Reason.UnsupportedMode -> R.string.smart_apply_unsupported_mode
    AndroidSmartRuntime514.Reason.Imported -> R.string.module_manager_raw_readonly
    AndroidSmartRuntime514.Reason.Complex -> R.string.smart_apply_complex
    AndroidSmartRuntime514.Reason.AdditionalCore -> R.string.smart_apply_additional_core
    AndroidSmartRuntime514.Reason.InvalidGraph, AndroidSmartRuntime514.Reason.NoBlockRoute -> R.string.smart_apply_invalid_route
    AndroidSmartRuntime514.Reason.Storage -> R.string.connection_modules_unavailable
    AndroidSmartRuntime514.Reason.Stale -> R.string.smart_apply_stale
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
private fun ExtraModuleSwitchCard(row: ExtraModuleRow, checked: Boolean, enabled: Boolean, onChange: (Boolean) -> Unit) {
    val savedLabel = stringResource(if (checked) R.string.module_manager_saved_on else R.string.module_manager_saved_off)
    ModuleCard {
        Row(
            Modifier.fillMaxWidth().testTag("modules-switch-${row.tag}")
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
                Text(savedLabel + " · " + stringResource(R.string.module_manager_next_connection),
                    style = MaterialTheme.typography.labelMedium, color = MaterialTheme.colorScheme.onSurfaceVariant)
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
