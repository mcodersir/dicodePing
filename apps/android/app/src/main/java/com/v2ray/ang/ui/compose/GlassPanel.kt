package com.v2ray.ang.ui.compose

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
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
import androidx.compose.ui.Alignment
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import dev.chrisbanes.haze.HazeState
import dev.chrisbanes.haze.HazeStyle
import dev.chrisbanes.haze.HazeTint
import dev.chrisbanes.haze.hazeEffect
import dev.chrisbanes.haze.hazeSource

internal val LocalGlassBackdrop = staticCompositionLocalOf<HazeState?> { null }

/** Static, neutral depth cues for the sampled backdrop; never animate it or capture a moving list. */
@Composable
internal fun GlassBackdrop(captureForBlur: Boolean = true) {
    val colors = MaterialTheme.colorScheme
    val dark = LocalDarkTheme.current
    val (glow, shade) = LocalGlassScene.current.backdropColors(dark)
    val state = if (captureForBlur) LocalGlassBackdrop.current else null
    Canvas(Modifier.fillMaxSize().then(if (state == null) Modifier else Modifier.hazeSource(state))) {
        drawRect(colors.background)
        drawCircle(glow,
            radius = size.width * 0.59f, center = Offset(size.width * 0.93f, size.height * 0.03f))
        drawCircle(shade,
            radius = size.width * 0.64f, center = Offset(size.width * 0.07f, size.height * 0.94f))
    }
}

@Composable
internal fun Modifier.glassPanel(
    selected: Boolean = false,
    blurBackdrop: Boolean = false,
    sampleBackdrop: Boolean = true,
    shape: Shape = MaterialTheme.shapes.large,
    tintOverride: Color? = null,
): Modifier {
    val colors = MaterialTheme.colorScheme
    val dark = LocalDarkTheme.current
    val state = if (blurBackdrop && sampleBackdrop) LocalGlassBackdrop.current else null
    val tint = tintOverride ?: if (selected) colors.primaryContainer else colors.surface
    val panel = clip(shape)
    val material = if (state != null) {
        panel.hazeEffect(
            state = state,
            style = HazeStyle(
                backgroundColor = colors.background,
                tint = HazeTint(tint.copy(alpha = if (selected) 0.79f else 0.59f)),
                fallbackTint = HazeTint(tint.copy(alpha = 0.94f)),
                blurRadius = 20.dp,
                noiseFactor = 0f,
            ),
        )
    } else {
        panel.background(tint.copy(alpha = if (blurBackdrop) 0.97f else if (selected) 0.85f else 0.68f))
    }
    val edge = colors.outline.copy(alpha = if (dark) 0.58f else 0.46f)
    return material.border(1.dp, edge, shape)
}

/** Static placeholders, never a partial progress bar. Real measurements use determinate indicators. */
@Composable
internal fun AppLoadingPlaceholder(modifier: Modifier = Modifier, compact: Boolean = false) {
    if (!LocalGlassAppearance.current) {
        if (compact) CircularProgressIndicator(modifier = modifier, strokeWidth = 2.dp)
        else LinearProgressIndicator(modifier = modifier, color = MaterialTheme.colorScheme.secondary)
        return
    }

    val shape = RoundedCornerShape(percent = 50)
    val colors = MaterialTheme.colorScheme
    val caption = stringResource(R.string.dicode_glass_loading)
    val announced = modifier.semantics {
        contentDescription = caption
        progressBarRangeInfo = ProgressBarRangeInfo.Indeterminate
    }
    if (compact) {
        val mark = colors.onSurfaceVariant.copy(alpha = 0.88f)
        Canvas(announced) {
            val radius = minOf(size.width / 10f, size.height * 0.28f, 2.dp.toPx())
            val centerY = size.height / 2f
            drawCircle(mark, radius, Offset(size.width * 0.23f, centerY))
            drawCircle(mark, radius, Offset(size.width * 0.5f, centerY))
            drawCircle(mark, radius, Offset(size.width * 0.77f, centerY))
        }
    } else {
        Column(
            announced.fillMaxWidth().padding(vertical = 3.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
            horizontalAlignment = Alignment.Start,
        ) {
            for ((width, tint) in listOf(
                0.65f to colors.onSurfaceVariant.copy(alpha = 0.28f),
                0.38f to colors.onSurfaceVariant.copy(alpha = 0.20f),
            )) {
                Box(Modifier.fillMaxWidth(width).height(5.dp).background(tint, shape))
            }
        }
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
    if (!glass) {
        DropdownMenu(
            expanded = expanded,
            onDismissRequest = onDismissRequest,
            modifier = modifier,
            scrollState = scrollState,
            containerColor = MaterialTheme.colorScheme.surface,
            tonalElevation = 3.dp,
            content = content,
        )
        return
    }
    DropdownMenu(
        expanded = expanded,
        onDismissRequest = onDismissRequest,
        modifier = modifier.glassPanel(blurBackdrop = true, sampleBackdrop = false),
        scrollState = scrollState,
        containerColor = Color.Transparent,
        shape = MaterialTheme.shapes.large,
        tonalElevation = 0.dp,
        content = content,
    )
}
