package com.v2ray.ang.ui.main

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.ui.res.stringResource
import com.v2ray.ang.R
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.LayoutDirection
import com.v2ray.ang.ui.compose.AppDivider
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel

@Composable
fun MainBottomBar(
    pingText: String,
    locationText: String,
    trafficText: String,
    onClick: () -> Unit,
) {
    val glass = LocalGlassAppearance.current
    val safeInsets = if (glass) WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal + WindowInsetsSides.Bottom)
        else WindowInsets.navigationBars
    val chrome = if (glass) Modifier.padding(horizontal = 12.dp, vertical = 8.dp)
        .glassPanel(blurBackdrop = true) else Modifier
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .then(if (glass) Modifier else Modifier.background(MaterialTheme.colorScheme.surface))
            .windowInsetsPadding(safeInsets)
            .then(chrome)
    ) {
        if (!glass) AppDivider()
        Row(
            modifier = Modifier
                .fillMaxWidth()
                .heightIn(min = 64.dp)
                .clickable(role = Role.Button, onClick = onClick)
                .padding(horizontal = 16.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.SpaceBetween
        ) {
            Column(modifier = Modifier.weight(1f)) {
                Text(text = pingText, color = MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodyMedium,
                    modifier = Modifier.semantics { contentDescription = pingText })
                if (locationText.isNotBlank()) Text(text = locationText, color = MaterialTheme.colorScheme.onSurfaceVariant, style = MaterialTheme.typography.bodySmall)
            }
            if (trafficText.isNotEmpty()) {
                Column(horizontalAlignment = Alignment.End, modifier = Modifier.padding(vertical = 6.dp)) {
                    Text(
                        text = stringResource(R.string.traffic_current_session_label),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        style = MaterialTheme.typography.labelSmall,
                    )
                    CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
                        Text(text = trafficText, color = MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodySmall)
                    }
                }
            }
        }
    }
}
