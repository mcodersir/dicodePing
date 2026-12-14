package com.v2ray.ang.ui.modules

import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Button
import androidx.compose.material3.FilterChip
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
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
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.FoxTelecomTransport
import com.v2ray.ang.core.FoxTelecomTransport.EntryPreset
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.extension.toastSuccess
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.appSwitchColors
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.perappproxy.PerAppProxyActivity
import com.v2ray.ang.ui.routing.RoutingSettingActivity
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun EntrySetupWizardCard(
    onProfileApplied: (String) -> Unit = {},
) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    val caps = remember(context) { FoxTelecomTransport.capabilities(context) }
    var selectedPreset by remember { mutableStateOf(EntryPreset.STRICT_IRAN_MASQUE) }
    var options by remember(caps) { mutableStateOf(FoxTelecomTransport.loadOptions(caps)) }
    var step by remember { mutableIntStateOf(1) }
    var advancedExpanded by remember { mutableStateOf(false) }
    var testing by remember { mutableStateOf(false) }
    var outcome by remember { mutableStateOf<FoxTelecomTransport.TestOutcome?>(null) }
    var chainFox by remember { mutableStateOf(FoxTelecomTransport.isWarpChainingEnabled()) }

    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .then(if (glass) Modifier.glassPanel() else Modifier)
            .testTag("entry-setup-wizard"),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.entry_wizard_title),
                style = MaterialTheme.typography.titleMedium,
                modifier = Modifier.semantics { heading() },
            )
            Text(
                text = stringResource(R.string.entry_wizard_subtitle),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )

            // Step indicator
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                listOf(
                    1 to R.string.entry_wizard_step1_short,
                    2 to R.string.entry_wizard_step2_short,
                    3 to R.string.entry_wizard_step3_short,
                ).forEach { (idx, labelRes) ->
                    FilterChip(
                        selected = step == idx,
                        onClick = { step = idx },
                        label = { Text(stringResource(labelRes), maxLines = 1) },
                    )
                }
            }

            // Step 1: Network preset
            Text(
                text = stringResource(R.string.entry_wizard_step1_title),
                style = MaterialTheme.typography.titleSmall,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                listOfNotNull(
                    EntryPreset.NORMAL to R.string.entry_wizard_preset_normal,
                    EntryPreset.STRICT_IRAN_MASQUE to R.string.entry_wizard_preset_strict_iran,
                    EntryPreset.BARE_WARP to R.string.entry_wizard_preset_bare_warp,
                    EntryPreset.TLS_FRAGMENT_SNI to R.string.entry_wizard_preset_tls_fragment,
                    (EntryPreset.PROTON_WARP_CHAIN to R.string.entry_wizard_preset_proton_chain).takeIf { caps.fox },
                    EntryPreset.GOOL_NAT64 to R.string.entry_wizard_preset_gool_nat64,
                    EntryPreset.WARP_PSIPHON to R.string.entry_wizard_preset_warp_psiphon,
                ).forEach { (preset, labelRes) ->
                    FilterChip(
                        selected = selectedPreset == preset,
                        onClick = {
                            selectedPreset = preset
                            val nextOptions = FoxTelecomTransport.optionsForPreset(preset, caps)
                            options = nextOptions
                            nextOptions.chainFox?.let { shouldChain ->
                                chainFox = shouldChain
                                FoxTelecomTransport.setWarpChainingEnabled(shouldChain)
                            }
                            outcome = null
                            step = 2
                        },
                        label = { Text(stringResource(labelRes), maxLines = 1) },
                    )
                }
            }

            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(6.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                listOf(
                    "chatgpt.com" to R.string.aether_sni_chip_irancell,
                    "grok.com" to R.string.aether_sni_chip_mci,
                    "android.chat.openai.com" to R.string.aether_sni_chip_android_openai,
                    "openai.com" to R.string.aether_sni_chip_openai,
                ).forEach { (sniValue, labelRes) ->
                    FilterChip(
                        selected = options.masqueSni.equals(sniValue, ignoreCase = true),
                        onClick = { options = options.copy(masqueSni = sniValue) },
                        label = { Text(stringResource(labelRes), maxLines = 1) },
                    )
                }
            }

            TextButton(onClick = { advancedExpanded = !advancedExpanded }) {
                Text(
                    stringResource(
                        if (advancedExpanded) R.string.entry_wizard_hide_advanced
                        else R.string.entry_wizard_show_advanced,
                    ),
                )
            }
            if (advancedExpanded) {
                OutlinedTextField(
                    value = options.masqueSni,
                    onValueChange = { options = options.copy(masqueSni = it) },
                    label = { Text(stringResource(R.string.aether_lab_masque_sni)) },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth(),
                )
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    listOf(null to "NAT64: Default", "auto" to "NAT64: Auto", "NL" to "NL", "GB" to "GB", "off" to "Off")
                        .forEach { (value, label) ->
                            FilterChip(
                                selected = options.nat64 == value,
                                onClick = { options = options.copy(nat64 = value) },
                                label = { Text(label, maxLines = 1) },
                            )
                        }
                }
                FlowRow(
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                    verticalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    listOf(null to "Opener: Default", "auto" to "Auto", "stun" to "STUN", "quic-v2" to "QUIC-v2", "off" to "Off")
                        .forEach { (value, label) ->
                            FilterChip(
                                selected = options.opener == value,
                                onClick = { options = options.copy(opener = value) },
                                label = { Text(label, maxLines = 1) },
                            )
                        }
                }
            }

            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.45f))

            // Step 2: Scan & Test clean endpoint
            Text(
                text = stringResource(R.string.entry_wizard_step2_title),
                style = MaterialTheme.typography.titleSmall,
            )
            OutlinedButton(
                onClick = {
                    if (testing) return@OutlinedButton
                    testing = true
                    step = 2
                    scope.launch {
                        try {
                            val res = FoxTelecomTransport.testAndScan(context, options)
                            outcome = res
                            if (res.ok) {
                                step = 3
                            }
                        } catch (cancelled: CancellationException) {
                            throw cancelled
                        } finally {
                            testing = false
                        }
                    }
                },
                enabled = !testing && caps.anyCore,
                modifier = Modifier.fillMaxWidth(),
            ) {
                if (testing) {
                    AppLoadingPlaceholder(Modifier.width(24.dp), compact = true)
                    Spacer(Modifier.width(8.dp))
                }
                Text(
                    stringResource(
                        if (testing) R.string.entry_wizard_testing else R.string.entry_wizard_test_button,
                    ),
                )
            }

            outcome?.let { res ->
                val summary = if (res.ok) {
                    stringResource(
                        R.string.entry_wizard_test_ok,
                        res.delayMs ?: 0L,
                        res.endpoint ?: "auto",
                    )
                } else {
                    stringResource(R.string.entry_wizard_test_fail, res.error ?: "timeout")
                }
                Text(
                    text = summary,
                    style = MaterialTheme.typography.bodySmall,
                    color = if (res.ok) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.error,
                )
            }

            HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.45f))

            // Step 3: Apply & optionally chain Fox
            Text(
                text = stringResource(R.string.entry_wizard_step3_title),
                style = MaterialTheme.typography.titleSmall,
            )
            if (caps.fox) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(10.dp),
                ) {
                    Column(Modifier.weight(1f)) {
                        Text(
                            text = stringResource(R.string.entry_wizard_chain_fox_title),
                            style = MaterialTheme.typography.bodyMedium,
                        )
                        Text(
                            text = stringResource(R.string.entry_wizard_chain_fox_summary),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    Switch(
                        checked = chainFox,
                        onCheckedChange = { enabled ->
                            chainFox = enabled
                            FoxTelecomTransport.setWarpChainingEnabled(enabled)
                        },
                        colors = appSwitchColors(),
                    )
                }
            }
            Button(
                onClick = {
                    val guid = FoxTelecomTransport.syncProfile(context, options)
                    FoxTelecomTransport.setWarpChainingEnabled(chainFox)
                    if (!chainFox) {
                        MmkvManager.setSelectServer(guid)
                    }
                    onProfileApplied(guid)
                    context.toastSuccess(R.string.entry_wizard_applied_toast)
                    step = 3
                },
                enabled = !testing && (caps.anyWarpOrMasque || caps.psiphon),
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(stringResource(R.string.entry_wizard_apply_button))
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun SplitRoutingQuickCard() {
    val context = LocalContext.current
    val perAppEnabled = MmkvManager.decodeSettingsBool(AppConfig.PREF_PER_APP_PROXY, false)
    val bypassMode = MmkvManager.decodeSettingsBool(AppConfig.PREF_BYPASS_APPS, false)
    val appCount = MmkvManager.decodeSettingsStringSet(AppConfig.PREF_PER_APP_PROXY_SET)?.size ?: 0
    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .then(if (glass) Modifier.glassPanel() else Modifier)
            .testTag("modules-split-routing-card"),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = stringResource(R.string.split_routing_card_title),
                style = MaterialTheme.typography.titleMedium,
                modifier = Modifier.semantics { heading() },
            )
            Text(
                text = if (perAppEnabled) {
                    stringResource(
                        if (bypassMode) R.string.split_routing_apps_bypass_summary
                        else R.string.split_routing_apps_proxy_summary,
                        appCount,
                    )
                } else {
                    stringResource(R.string.split_routing_apps_all_summary)
                },
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                OutlinedButton(
                    onClick = { context.startActivity(Intent(context, PerAppProxyActivity::class.java)) },
                ) {
                    Text(stringResource(R.string.split_routing_manage_apps))
                }
                OutlinedButton(
                    onClick = { context.startActivity(Intent(context, RoutingSettingActivity::class.java)) },
                ) {
                    Text(stringResource(R.string.split_routing_manage_sites))
                }
            }
        }
    }
}
