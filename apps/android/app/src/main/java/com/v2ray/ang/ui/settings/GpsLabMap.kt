package com.v2ray.ang.ui.settings

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp

/** Deliberately approximate built-in atlas. No tiles, web map, API keys, or network. */
@Composable
internal fun GpsLabMap(selected: MockGpsPoint?, description: String, onPick: (MockGpsPoint) -> Unit,
                       modifier: Modifier = Modifier) {
    val select by rememberUpdatedState(onPick)
    val colors = MaterialTheme.colorScheme
    Canvas(modifier.aspectRatio(2f)
        .semantics { contentDescription = description }
        .pointerInput(Unit) {
            detectTapGestures { location ->
                if (size.width > 0 && size.height > 0)
                    GpsLabProjection.point(location.x.toDouble() / size.width, location.y.toDouble() / size.height)
                        ?.let(select)
            }
        }) {
        drawRect(colors.surfaceVariant)
        val grid = colors.onSurfaceVariant.copy(alpha = 0.26f)
        for (x in 1..11) {
            val position = size.width * x / 12
            drawLine(grid, Offset(position, 0f), Offset(position, size.height), 1.dp.toPx())
        }
        for (y in 1..5) {
            val position = size.height * y / 6
            drawLine(grid, Offset(0f, position), Offset(size.width, position), 1.dp.toPx())
        }
        for (outline in outlines) {
            val shape = Path()
            for (index in 0 until (outline.size - 1) step 2) {
                val x = ((outline[index] + 180f) / 360f) * size.width
                val y = ((90f - outline[index + 1]) / 180f) * size.height
                if (index == 0) shape.moveTo(x, y) else shape.lineTo(x, y)
            }
            shape.close()
            drawPath(shape, colors.secondaryContainer)
            drawPath(shape, colors.onSecondaryContainer.copy(alpha = 0.55f), style = Stroke(1.dp.toPx()))
        }
        selected?.let {
            val fraction = GpsLabProjection.project(it)
            val center = Offset(
                (fraction.x * size.width).toFloat().coerceIn(0f, size.width),
                (fraction.y * size.height).toFloat().coerceIn(0f, size.height),
            )
            drawCircle(colors.surface, radius = 7.dp.toPx(), center = center)
            drawCircle(colors.primary, radius = 5.dp.toPx(), center = center)
        }
    }
}

private val outlines = arrayOf(
    intArrayOf(-169, 63, -145, 71, -126, 69, -107, 73, -83, 73, -61, 61, -55, 49, -68, 44, -77, 34, -81, 25, -90, 29, -98, 20, -85, 16, -79, 8, -88, 14, -108, 24, -125, 48, -139, 57, -162, 60),
    intArrayOf(-81, 12, -69, 12, -48, 3, -34, -7, -42, -23, -54, -34, -66, -55, -72, -48, -75, -24, -81, -3),
    intArrayOf(-72, 60, -49, 61, -20, 73, -23, 81, -53, 84, -67, 78),
    intArrayOf(-10, 36, -11, 56, 1, 54, 21, 70, 40, 68, 61, 74, 105, 74, 138, 70, 166, 62, 179, 66, 175, 52, 153, 48, 142, 44, 131, 31, 123, 22, 107, 11, 109, 1, 96, 14, 85, 23, 79, 9, 70, 25, 58, 26, 45, 12, 36, 29, 28, 40, 19, 39, 15, 45, 6, 42),
    intArrayOf(-17, 35, 5, 37, 25, 32, 34, 31, 44, 11, 52, 10, 43, -13, 32, -28, 19, -35, 11, -28, 10, -15, -3, 4, -14, 11),
    intArrayOf(112, -12, 130, -11, 145, -15, 154, -27, 148, -40, 134, -35, 115, -33),
    intArrayOf(96, 4, 113, 6, 122, 1, 139, -3, 150, -8, 137, -9, 112, -7, 102, -4),
    intArrayOf(47, -13, 50, -14, 49, -24, 43, -26),
    intArrayOf(166, -34, 179, -37, 172, -48, 166, -46),
    intArrayOf(-180, -69, -138, -70, -116, -75, -78, -74, -58, -63, -51, -70, -17, -72, 23, -71, 57, -69, 87, -65, 126, -67, 160, -74, 180, -68, 180, -82, -180, -82),
)
