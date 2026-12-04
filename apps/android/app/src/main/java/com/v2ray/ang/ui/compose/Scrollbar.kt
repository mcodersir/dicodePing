package com.v2ray.ang.ui.compose

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.ScrollState
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.snapshotFlow
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Paint
import androidx.compose.ui.graphics.drawscope.ContentDrawScope
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.currentStateAsState
import com.v2ray.ang.extension.delay
import kotlinx.coroutines.flow.collectLatest

data class ScrollbarConfig(
    val thickness: Dp = 4.dp,
    val minThumbSize: Dp = 24.dp,
    val thumbColor: Color = Color.Unspecified,
    val trackColor: Color = Color.Transparent,
    val padding: Dp = 2.dp,
    val cornerRadius: Dp = 2.dp,
    val fadeOutDurationMs: Int = 1500,
    val fadeAnimDurationMs: Int = 300,
)

private data class ScrollbarThumb(val offset: Float, val length: Float, val trackLength: Float)

@Composable
private fun <T> rememberScrollbarAlpha(
    key: Any,
    config: ScrollbarConfig,
    position: () -> T,
): State<Float> {
    val alpha = remember(key) { Animatable(0f) }
    val lifecycleState = LocalLifecycleOwner.current.lifecycle.currentStateAsState()
    LaunchedEffect(key, config.fadeOutDurationMs, config.fadeAnimDurationMs) {
        snapshotFlow(position).collectLatest {
            alpha.snapTo(1f)
            delay(config.fadeOutDurationMs.toLong())
            alpha.animateTo(0f, tween(config.fadeAnimDurationMs))
        }
    }
    return remember(alpha, lifecycleState) {
        derivedStateOf {
            if (lifecycleState.value == Lifecycle.State.RESUMED) alpha.value else 0f
        }
    }
}

@Composable
private fun scrollbarThumbColor(config: ScrollbarConfig): Color =
    if (config.thumbColor == Color.Unspecified) MaterialTheme.colorScheme.secondary.copy(alpha = 0.7f)
    else config.thumbColor

private fun calculateThumb(
    viewport: Float,
    contentLength: Float,
    scrolled: Float,
    minLength: Float,
): ScrollbarThumb? {
    if (viewport <= 0f || contentLength <= viewport) return null
    val length = (viewport * viewport / contentLength).coerceAtLeast(minLength).coerceAtMost(viewport * 0.5f)
    val offset = (scrolled / (contentLength - viewport)).coerceIn(0f, 1f) * (viewport - length)
    return ScrollbarThumb(offset, length, viewport)
}

private fun DrawScope.drawVerticalScrollbar(
    thumb: ScrollbarThumb,
    alpha: Float,
    config: ScrollbarConfig,
    thumbColor: Color,
) {
    val thickness = config.thickness.toPx()
    val padding = config.padding.toPx()
    val radius = CornerRadius(config.cornerRadius.toPx())
    val x = if (layoutDirection == LayoutDirection.Rtl) padding else size.width - thickness - padding
    if (config.trackColor != Color.Transparent) {
        drawRoundRect(
            config.trackColor.copy(alpha = config.trackColor.alpha * alpha),
            Offset(x, 0f),
            Size(thickness, thumb.trackLength),
            radius
        )
    }
    drawRoundRect(
        thumbColor.copy(alpha = thumbColor.alpha * alpha),
        Offset(x, thumb.offset),
        Size(thickness, thumb.length),
        radius
    )
}

private fun DrawScope.drawHorizontalScrollbar(
    thumb: ScrollbarThumb,
    alpha: Float,
    config: ScrollbarConfig,
    thumbColor: Color,
) {
    val thickness = config.thickness.toPx()
    val y = size.height - thickness - config.padding.toPx()
    val radius = CornerRadius(config.cornerRadius.toPx())
    if (config.trackColor != Color.Transparent) {
        drawRoundRect(
            config.trackColor.copy(alpha = config.trackColor.alpha * alpha),
            Offset(0f, y),
            Size(thumb.trackLength, thickness),
            radius
        )
    }
    drawRoundRect(
        thumbColor.copy(alpha = thumbColor.alpha * alpha),
        Offset(thumb.offset, y),
        Size(thumb.length, thickness),
        radius
    )
}

/**
 * A short mask on edges that actually clip more content. At the ends, the corresponding fade
 * disappears so the first and last controls stay readable. The scrollbar itself is drawn later.
 */
private fun ContentDrawScope.drawScrollContent(
    glass: Boolean,
    before: Boolean,
    after: Boolean,
    horizontal: Boolean,
    layerPaint: Paint,
) {
    val length = if (horizontal) size.width else size.height
    val band = minOf(14.dp.toPx(), length / 4f)
    if (!glass || (!before && !after) || band <= 0f || size.width < 24.dp.toPx() || size.height < 24.dp.toPx()) {
        drawContent()
        return
    }

    val canvas = drawContext.canvas
    canvas.saveLayer(Rect(Offset.Zero, size), layerPaint)
    try {
        drawContent()
        // Leave the actual backdrop intact; unlike a solid-colored overlay this does not add
        // a bar or seam over a tinted, translucent panel.
        val edgeMask = Color.Black.copy(alpha = 0.18f)
        fun mask(start: Float, end: Float, first: Color, last: Color) {
            val brush = if (horizontal) Brush.horizontalGradient(listOf(first, last), start, end)
                else Brush.verticalGradient(listOf(first, last), start, end)
            drawRect(
                brush = brush,
                topLeft = if (horizontal) Offset(start, 0f) else Offset(0f, start),
                size = if (horizontal) Size(end - start, size.height) else Size(size.width, end - start),
                blendMode = BlendMode.DstIn,
            )
        }
        if (before) mask(0f, band, edgeMask, Color.Black)
        if (after) mask(length - band, length, Color.Black, edgeMask)
    } finally {
        canvas.restore()
    }
}

/** For editors that intentionally draw the scrollbar in an overlay separate from the viewport. */
internal fun Modifier.glassScrollEdges(state: ScrollState, horizontal: Boolean = false): Modifier = composed {
    val glass = LocalGlassAppearance.current
    val layerPaint = remember { Paint() }
    drawWithContent {
        val flip = horizontal && layoutDirection == LayoutDirection.Rtl
        drawScrollContent(
            glass,
            before = if (flip) state.canScrollForward else state.canScrollBackward,
            after = if (flip) state.canScrollBackward else state.canScrollForward,
            horizontal = horizontal,
            layerPaint = layerPaint,
        )
    }
}

fun Modifier.verticalScrollbar(scrollState: ScrollState, config: ScrollbarConfig = ScrollbarConfig()): Modifier = composed {
    val alpha = rememberScrollbarAlpha(scrollState, config) { scrollState.value }
    val thumbColor = scrollbarThumbColor(config)
    val glass = LocalGlassAppearance.current
    val layerPaint = remember { Paint() }
    drawWithContent {
        drawScrollContent(glass, scrollState.canScrollBackward, scrollState.canScrollForward, false, layerPaint)
        if (alpha.value <= 0f) return@drawWithContent
        val viewport = size.height
        val contentLength = viewport + scrollState.maxValue
        val thumb = calculateThumb(viewport, contentLength, scrollState.value.toFloat(), config.minThumbSize.toPx())
            ?: return@drawWithContent
        drawVerticalScrollbar(thumb, alpha.value, config, thumbColor)
    }
}

fun Modifier.horizontalScrollbar(scrollState: ScrollState, config: ScrollbarConfig = ScrollbarConfig()): Modifier = composed {
    val alpha = rememberScrollbarAlpha(scrollState, config) { scrollState.value }
    val thumbColor = scrollbarThumbColor(config)
    val glass = LocalGlassAppearance.current
    val layerPaint = remember { Paint() }
    drawWithContent {
        val rtl = layoutDirection == LayoutDirection.Rtl
        drawScrollContent(
            glass,
            before = if (rtl) scrollState.canScrollForward else scrollState.canScrollBackward,
            after = if (rtl) scrollState.canScrollBackward else scrollState.canScrollForward,
            horizontal = true,
            layerPaint = layerPaint,
        )
        if (alpha.value <= 0f) return@drawWithContent
        val viewport = size.width
        val contentLength = viewport + scrollState.maxValue
        val thumb = calculateThumb(viewport, contentLength, scrollState.value.toFloat(), config.minThumbSize.toPx())
            ?: return@drawWithContent
        drawHorizontalScrollbar(
            if (rtl) thumb.copy(offset = thumb.trackLength - thumb.length - thumb.offset) else thumb,
            alpha.value, config, thumbColor,
        )
    }
}

fun Modifier.verticalScrollbar(lazyListState: LazyListState, config: ScrollbarConfig = ScrollbarConfig()): Modifier = composed {
    val alpha = rememberScrollbarAlpha(lazyListState, config) {
        lazyListState.firstVisibleItemIndex to lazyListState.firstVisibleItemScrollOffset
    }
    val thumbColor = scrollbarThumbColor(config)
    val glass = LocalGlassAppearance.current
    val layerPaint = remember { Paint() }
    drawWithContent {
        drawScrollContent(glass, lazyListState.canScrollBackward, lazyListState.canScrollForward, false, layerPaint)
        val layout = lazyListState.layoutInfo
        val visible = layout.visibleItemsInfo
        if (alpha.value <= 0f || visible.isEmpty()) return@drawWithContent
        val viewport = layout.viewportSize.height.toFloat()
        val averageItemHeight = visible.sumOf { it.size } / visible.size.toFloat()
        val scrolled = visible.first().index * averageItemHeight + layout.viewportStartOffset - visible.first().offset
        val contentLength = averageItemHeight * layout.totalItemsCount
        val thumb = calculateThumb(viewport, contentLength, scrolled, config.minThumbSize.toPx())
            ?: return@drawWithContent
        drawVerticalScrollbar(thumb, alpha.value, config, thumbColor)
    }
}

fun Modifier.verticalScrollbar(lazyGridState: LazyGridState, config: ScrollbarConfig = ScrollbarConfig()): Modifier = composed {
    val alpha = rememberScrollbarAlpha(lazyGridState, config) {
        lazyGridState.firstVisibleItemIndex to lazyGridState.firstVisibleItemScrollOffset
    }
    val thumbColor = scrollbarThumbColor(config)
    val glass = LocalGlassAppearance.current
    val layerPaint = remember { Paint() }
    drawWithContent {
        drawScrollContent(glass, lazyGridState.canScrollBackward, lazyGridState.canScrollForward, false, layerPaint)
        val layout = lazyGridState.layoutInfo
        val visible = layout.visibleItemsInfo
        if (alpha.value <= 0f || visible.isEmpty()) return@drawWithContent
        val rows = visible.groupBy { it.row }
        val averageRowHeight = rows.values.map { row -> row.maxOf { it.size.height } }.average().toFloat()
        val columns = rows.values.first().size
        val totalRows = (layout.totalItemsCount + columns - 1) / columns
        val first = visible.first()
        val scrolled = first.row * averageRowHeight + layout.viewportStartOffset - first.offset.y
        val viewport = layout.viewportSize.height.toFloat()
        val contentLength = averageRowHeight * totalRows
        val thumb = calculateThumb(viewport, contentLength, scrolled, config.minThumbSize.toPx())
            ?: return@drawWithContent
        drawVerticalScrollbar(thumb, alpha.value, config, thumbColor)
    }
}
