package com.v2ray.ang.ui.main

import android.content.ClipData
import android.os.PersistableBundle
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.ClipEntry
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.dto.ConnectionTestResult
import com.v2ray.ang.ui.compose.AppDivider
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.ToastType
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.compose.verticalScrollbar
import kotlinx.coroutines.launch

@Composable
internal fun MainConnectionStatus(
    compactStatus: String,
    fullStatus: String,
    result: ConnectionTestResult?,
    trafficText: String,
    isRunning: Boolean,
    isTesting: Boolean,
    onTest: () -> Unit,
) {
    var showDetails by rememberSaveable { mutableStateOf(false) }
    MainBottomBar(
        pingText = compactStatus,
        countryCode = connectionCountryCode(result?.country),
        latencyText = result?.delayMillis?.takeIf { it >= 0L }
            ?.let { stringResource(R.string.server_test_delay_value, it) },
        trafficText = trafficText,
        onClick = { showDetails = true },
    )
    if (showDetails) {
        MainConnectionDetails(
            status = fullStatus,
            result = result,
            trafficText = trafficText,
            isRunning = isRunning,
            isTesting = isTesting,
            onTest = onTest,
            onDismiss = { showDetails = false },
        )
    }
}

@Composable
internal fun MainBottomBar(
    pingText: String,
    countryCode: String?,
    trafficText: String,
    onClick: () -> Unit,
    latencyText: String? = null,
) {
    val glass = LocalGlassAppearance.current
    val safeInsets = if (glass) WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal + WindowInsetsSides.Bottom)
        else WindowInsets.navigationBars
    val chrome = if (glass) Modifier.padding(horizontal = 12.dp, vertical = 8.dp)
        .glassPanel(blurBackdrop = true) else Modifier
    val openDetails = stringResource(R.string.connection_status_details)
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .then(if (glass) Modifier else Modifier.background(MaterialTheme.colorScheme.surface))
            .windowInsetsPadding(safeInsets)
            .then(chrome)
    ) {
        if (!glass) AppDivider()
        BoxWithConstraints(
            Modifier
                .fillMaxWidth()
                .heightIn(min = 64.dp)
                .clickable(onClickLabel = openDetails, role = Role.Button, onClick = onClick)
                .padding(horizontal = 12.dp, vertical = 6.dp),
            contentAlignment = Alignment.CenterStart,
        ) {
            val stacked = trafficText.isNotEmpty() &&
                (maxWidth < 360.dp || LocalDensity.current.fontScale >= 1.20f)
            if (stacked) {
                Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(3.dp)) {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                        StatusSummary(pingText, countryCode, latencyText, Modifier.weight(1f))
                        ConnectionDetailsIndicator()
                    }
                    ConnectionTraffic(trafficText, Alignment.Start, Modifier.fillMaxWidth())
                }
            } else {
                Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    StatusSummary(pingText, countryCode, latencyText, Modifier.weight(1f))
                    if (trafficText.isNotEmpty()) {
                        ConnectionTraffic(trafficText, Alignment.End, Modifier.weight(1f, fill = false))
                    }
                    ConnectionDetailsIndicator()
                }
            }
        }
    }
}

@Composable
private fun StatusSummary(status: String, countryCode: String?, latencyText: String?, modifier: Modifier) {
    Column(modifier) {
        Text(status, modifier = Modifier.fillMaxWidth(), style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurface, maxLines = 2, overflow = TextOverflow.Ellipsis)
        if (countryCode != null || latencyText != null) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(5.dp)) {
                if (countryCode != null) {
                    FoxFlag(countryCode, width = 17.dp, height = 12.dp, announce = false)
                    // An exact, font-scaled slot keeps the flag/code pair predictable
                    // in RTL and avoids measuring the code against the full row width.
                    val codeWidth = (28.dp * LocalDensity.current.fontScale.coerceIn(1f, 2.5f))
                    Text(
                        text = countryCode,
                        modifier = Modifier.widthIn(min = 28.dp, max = 72.dp).size(width = codeWidth.coerceAtMost(72.dp), height = 18.dp),
                        style = MaterialTheme.typography.labelSmall.copy(textDirection = TextDirection.Ltr),
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        textAlign = TextAlign.Center,
                        softWrap = false,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
                if (latencyText != null) {
                    Text(latencyText, modifier = Modifier.weight(1f), style = MaterialTheme.typography.labelSmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant, maxLines = 1, overflow = TextOverflow.Ellipsis)
                }
            }
        }
    }
}

@Composable
private fun ConnectionTraffic(trafficText: String, alignment: Alignment.Horizontal, modifier: Modifier = Modifier) {
    Column(modifier, horizontalAlignment = alignment) {
        Text(stringResource(R.string.traffic_current_session_label), color = MaterialTheme.colorScheme.onSurfaceVariant,
            style = MaterialTheme.typography.labelSmall, maxLines = 1, overflow = TextOverflow.Ellipsis)
        CompositionLocalProvider(LocalLayoutDirection provides LayoutDirection.Ltr) {
            Text(trafficText, modifier = Modifier.fillMaxWidth(),
                color = MaterialTheme.colorScheme.onSurface, style = MaterialTheme.typography.bodySmall,
                maxLines = 2, overflow = TextOverflow.Ellipsis)
        }
    }
}

@Composable
private fun ConnectionDetailsIndicator() {
    Icon(
        painterResource(R.drawable.ic_connection_info),
        contentDescription = null, // The parent button already announces the action.
        tint = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = Modifier.size(19.dp),
    )
}

/** Keep the complete address in the dialog and clipboard only, not in the compact bar. */
@Composable
internal fun MainConnectionDetails(
    status: String,
    result: ConnectionTestResult?,
    trafficText: String = "",
    isRunning: Boolean,
    isTesting: Boolean,
    onTest: () -> Unit,
    onDismiss: () -> Unit,
) {
    val scroll = rememberScrollState()
    val clipboard = LocalClipboard.current
    val scope = rememberCoroutineScope()
    val address = result?.ipAddress?.takeIf { it.isNotBlank() }
    val country = connectionCountryCode(result?.country)
    // Resolve in the host composition: the platform Dialog has a separate window
    // and may otherwise select resources from the current device locale.
    val title = stringResource(R.string.connection_status_details)
    val countryLabel = if (country != null) stringResource(R.string.connection_status_country_format, country) else null
    val trafficLabel = stringResource(R.string.traffic_current_session_label)
    val exitIpLabel = stringResource(R.string.connection_status_exit_ip)
    val copyLabel = stringResource(R.string.connection_status_copy_ip)
    val noIpLabel = stringResource(R.string.connection_status_no_ip)
    val closeLabel = stringResource(R.string.action_close)
    val testLabel = stringResource(if (isRunning) R.string.connection_status_retest else R.string.connection_status_connect_test)
    GlassAlertDialog(
        title = { Text(title) },
        onDismissRequest = onDismiss,
        kind = if (result != null && result.delayMillis < 0) ToastType.WARNING else null,
        text = {
            Column(
                Modifier.fillMaxWidth().heightIn(max = 320.dp).verticalScrollbar(scroll).verticalScroll(scroll),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(status)
                if (country != null) {
                    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                        FoxFlag(country, width = 20.dp, height = 14.dp, announce = false)
                        Text(countryLabel.orEmpty())
                    }
                }
                if (trafficText.isNotBlank()) {
                    Text(trafficLabel, style = MaterialTheme.typography.labelMedium)
                    Text(trafficText, style = MaterialTheme.typography.bodyMedium.copy(textDirection = TextDirection.Ltr))
                }
                if (address != null) {
                    Text(exitIpLabel, style = MaterialTheme.typography.labelMedium)
                    SelectionContainer {
                        Text(
                            address,
                            modifier = Modifier.fillMaxWidth(),
                            style = MaterialTheme.typography.bodySmall.copy(
                                fontFamily = FontFamily.Monospace, textDirection = TextDirection.Ltr,
                            ),
                        )
                    }
                    TextButton(onClick = {
                        scope.launch {
                            val data = ClipData.newPlainText(copyLabel, address)
                            // Android 13+ suppresses the clipboard preview for sensitive text.
                            data.description.extras = PersistableBundle().apply {
                                putBoolean("android.content.extra.IS_SENSITIVE", true)
                            }
                            clipboard.setClipEntry(ClipEntry(data))
                        }
                    }) { Text(copyLabel) }
                } else if (isRunning && !isTesting) {
                    Text(noIpLabel,
                        color = MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
        },
        confirmButton = { TextButton(onClick = onDismiss) { Text(closeLabel) } },
        dismissButton = {
            TextButton(onClick = onTest, enabled = !isTesting) {
                Text(testLabel)
            }
        },
    )
}

internal fun connectionCountryCode(value: String?): String? =
    value?.takeIf { code -> code.length == 2 && code.all { it in 'A'..'Z' || it in 'a'..'z' } }
        ?.uppercase(java.util.Locale.ROOT)
