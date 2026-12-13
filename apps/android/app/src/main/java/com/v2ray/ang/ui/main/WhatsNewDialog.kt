package com.v2ray.ang.ui.main

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.ToastType

internal const val WHATS_NEW_VERSION = "5.1.92"

internal data class WhatsNewSection(val titleRes: Int, val items: List<Int>)

internal val whatsNewSections = listOf(
    WhatsNewSection(
        titleRes = R.string.whats_new_section_features,
        items = listOf(
            R.string.whats_new_5192_feature_aether_250,
            R.string.whats_new_5192_feature_entry_wizard,
            R.string.whats_new_5192_feature_real_gps,
            R.string.whats_new_5192_feature_split_routing,
        ),
    ),
    WhatsNewSection(
        titleRes = R.string.whats_new_section_fixes,
        items = listOf(
            R.string.whats_new_5192_fix_realping_crash,
            R.string.whats_new_5192_fix_split_catalog,
            R.string.whats_new_5192_fix_fox_chain,
            R.string.whats_new_5192_fix_aether_cli,
        ),
    ),
)

internal fun shouldShowWhatsNew(): Boolean =
    MmkvManager.decodeSettingsString(AppConfig.PREF_WHATS_NEW_LAST_SEEN_VERSION) != WHATS_NEW_VERSION

internal fun markWhatsNewSeen() {
    MmkvManager.encodeSettings(AppConfig.PREF_WHATS_NEW_LAST_SEEN_VERSION, WHATS_NEW_VERSION)
}

@Composable
internal fun WhatsNewDialog(onDismiss: () -> Unit) {
    GlassAlertDialog(
        onDismissRequest = onDismiss,
        kind = ToastType.INFO,
        title = { Text(stringResource(R.string.whats_new_title, WHATS_NEW_VERSION)) },
        text = {
            Column(
                modifier = Modifier
                    .fillMaxWidth()
                    .verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Text(
                    text = stringResource(R.string.whats_new_intro),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                whatsNewSections.forEach { section ->
                    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        Text(
                            text = stringResource(section.titleRes),
                            style = MaterialTheme.typography.titleSmall,
                            color = MaterialTheme.colorScheme.primary,
                        )
                        section.items.forEach { itemRes ->
                            Row(
                                modifier = Modifier.fillMaxWidth(),
                                horizontalArrangement = Arrangement.spacedBy(8.dp),
                                verticalAlignment = Alignment.Top,
                            ) {
                                Text(
                                    text = "•",
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.primary,
                                    modifier = Modifier.padding(top = 1.dp),
                                )
                                Text(
                                    text = stringResource(itemRes),
                                    style = MaterialTheme.typography.bodyMedium,
                                )
                            }
                        }
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(stringResource(R.string.whats_new_dismiss))
            }
        },
    )
}
