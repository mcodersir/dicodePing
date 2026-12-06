package com.v2ray.ang.ui.compose

import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.window.DialogProperties
import androidx.compose.ui.unit.dp

/** Keeps Material's focus, keyboard and accessibility behavior in the native dialog window. */
@Composable
internal fun GlassAlertDialog(
    onDismissRequest: () -> Unit,
    confirmButton: @Composable () -> Unit,
    dismissButton: (@Composable () -> Unit)? = null,
    title: (@Composable () -> Unit)? = null,
    text: (@Composable () -> Unit)? = null,
    containerColor: Color = MaterialTheme.colorScheme.surface,
    kind: ToastType? = null,
    properties: DialogProperties = DialogProperties(),
    modifier: Modifier = Modifier,
) {
    val shape = MaterialTheme.shapes.extraLarge
    val icon: (@Composable () -> Unit)? = if (kind == null) null else { { NoticeIcon(kind) } }
    AlertDialog(
        onDismissRequest = onDismissRequest,
        confirmButton = confirmButton,
        dismissButton = dismissButton,
        icon = icon,
        title = title,
        text = text,
        // A platform Dialog is a separate window. Do not sample the Activity's Haze layer.
        modifier = modifier.glassPanel(blurBackdrop = true, sampleBackdrop = false, shape = shape, tintOverride = containerColor),
        shape = shape,
        containerColor = Color.Transparent,
        titleContentColor = MaterialTheme.colorScheme.onSurface,
        textContentColor = MaterialTheme.colorScheme.onSurface,
        tonalElevation = 0.dp,
        properties = properties,
    )
}
