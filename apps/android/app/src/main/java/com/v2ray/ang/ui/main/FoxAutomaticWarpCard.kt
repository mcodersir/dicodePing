package com.v2ray.ang.ui.main

import androidx.annotation.StringRes
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.glassPanel

internal enum class FoxEntryPresentation(@StringRes val label: Int?) {
    Idle(null),
    TryingDirect(R.string.fox_auto_warp_trying_direct),
    TryingWarp(R.string.fox_auto_warp_trying_warp),
    ConnectedWarp(R.string.fox_auto_warp_connected_warp),
    ConnectedDirect(R.string.fox_auto_warp_connected_direct),
    WarpFailed(R.string.fox_auto_warp_warp_failed),
}

/** The live screen may supply capability only once the real transport is available.
 * Availability is not a user preference. The transport reports route status independently. */
@Composable
internal fun FoxAutomaticWarpCard(
    available: Boolean,
    enabled: Boolean,
    status: FoxEntryPresentation,
    glass: Boolean,
    onToggleForNextConnection: (Boolean) -> Unit,
) {
    if (!available) return
    Surface(
        modifier = Modifier.fillMaxWidth().then(if (glass) Modifier.glassPanel() else Modifier),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainer,
        shape = RoundedCornerShape(20.dp),
    ) {
        Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(
                Modifier.fillMaxWidth().testTag("fox-auto-warp-toggle")
                    .toggleable(value = enabled, role = Role.Switch, onValueChange = onToggleForNextConnection)
                    .heightIn(min = 48.dp),
                horizontalArrangement = Arrangement.spacedBy(10.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(stringResource(R.string.fox_auto_warp_title), Modifier.weight(1f), style = MaterialTheme.typography.titleMedium)
                Switch(checked = enabled, onCheckedChange = null)
            }
            Text(stringResource(R.string.fox_auto_warp_body), style = MaterialTheme.typography.bodyMedium)
            status.label?.let {
                Text(
                    stringResource(it), Modifier.testTag("fox-auto-warp-status").semantics { liveRegion = LiveRegionMode.Polite },
                    color = MaterialTheme.colorScheme.onSurface,
                    style = MaterialTheme.typography.bodyMedium,
                )
            }
        }
    }
}
