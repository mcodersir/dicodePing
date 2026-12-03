package com.v2ray.ang.ui.compose

import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import dev.chrisbanes.haze.HazeState
import dev.chrisbanes.haze.HazeStyle
import dev.chrisbanes.haze.HazeTint
import dev.chrisbanes.haze.hazeEffect
import dev.chrisbanes.haze.hazeSource

internal val LocalGlassBackdrop = staticCompositionLocalOf<HazeState?> { null }

@Composable
internal fun Modifier.glassBackdrop(): Modifier = background(
    if (LocalDarkTheme.current) Color.Black else Color.White
)

@Composable
internal fun Modifier.captureGlassBackdrop(): Modifier {
    val state = LocalGlassBackdrop.current ?: return this
    return hazeSource(state)
}

@Composable
internal fun Modifier.glassPanel(selected: Boolean = false, blurBackdrop: Boolean = false): Modifier {
    val colors = MaterialTheme.colorScheme
    val shape = MaterialTheme.shapes.large
    val dark = LocalDarkTheme.current
    val state = if (blurBackdrop) LocalGlassBackdrop.current else null
    val tint = if (selected) colors.primaryContainer else colors.surface
    val panel = clip(shape)
    val material = if (state != null) {
        panel.hazeEffect(
            state = state,
            style = HazeStyle(
                backgroundColor = colors.background,
                tint = HazeTint(tint.copy(alpha = 0.83f)),
                fallbackTint = HazeTint(tint.copy(alpha = 0.97f)),
                blurRadius = 24.dp,
                noiseFactor = 0f,
            ),
        )
    } else {
        panel.background(tint.copy(alpha = if (blurBackdrop) 0.97f else if (selected) 0.85f else 0.68f))
    }
    val edge = if (dark) Color.White.copy(alpha = 0.28f) else Color.Black.copy(alpha = 0.20f)
    return material.border(1.dp, edge, shape)
}

@Composable
internal fun AppLoadingPlaceholder(modifier: Modifier = Modifier, compact: Boolean = false) {
    if (LocalGlassAppearance.current) {
        val shape = RoundedCornerShape(50)
        val colors = MaterialTheme.colorScheme
        Box(
            modifier.height(6.dp)
                .background(colors.outlineVariant.copy(alpha = 0.55f), shape)
                .border(1.dp, colors.outline.copy(alpha = 0.55f), shape)
                .semantics { progressBarRangeInfo = ProgressBarRangeInfo.Indeterminate },
        )
    } else if (compact) {
        CircularProgressIndicator(modifier = modifier, strokeWidth = 2.dp)
    } else {
        LinearProgressIndicator(modifier = modifier, color = MaterialTheme.colorScheme.secondary)
    }
}

@Composable
internal fun GlassDropdownMenu(
    expanded: Boolean,
    onDismissRequest: () -> Unit,
    modifier: Modifier = Modifier,
    scrollState: ScrollState = rememberScrollState(),
    content: @Composable ColumnScope.() -> Unit
) {
    val glass = LocalGlassAppearance.current
    DropdownMenu(
        expanded = expanded,
        onDismissRequest = onDismissRequest,
        modifier = if (glass) modifier.glassPanel(blurBackdrop = true) else modifier,
        scrollState = scrollState,
        containerColor = if (glass) Color.Transparent else MaterialTheme.colorScheme.surface,
        tonalElevation = if (glass) 0.dp else 3.dp,
        content = content,
    )
}
