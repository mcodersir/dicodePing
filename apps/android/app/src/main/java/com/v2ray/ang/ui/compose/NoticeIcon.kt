package com.v2ray.ang.ui.compose

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.size
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R

/** Shape, contrast and an accessibility label identify severity separately from color. */
@Composable
internal fun NoticeIcon(type: ToastType) {
    val dark = LocalDarkTheme.current
    val (label, color) = when (type) {
        ToastType.SUCCESS -> R.string.dicode_notice_success to (if (dark) Color(0xFF98E4C0) else Color(0xFF126644))
        ToastType.WARNING -> R.string.dicode_notice_warning to (if (dark) Color(0xFFFFCF85) else Color(0xFF854700))
        ToastType.ERROR -> R.string.dicode_notice_error to MaterialTheme.colorScheme.error
        else -> R.string.dicode_notice_info to (if (dark) Color(0xFFB0D4FF) else Color(0xFF225080))
    }
    val description = stringResource(label)
    Canvas(Modifier.size(24.dp).semantics { contentDescription = description }) {
        val w = size.width
        val h = size.height
        val strokeWidth = 1.65.dp.toPx()
        val stroke = Stroke(width = strokeWidth, cap = StrokeCap.Round, join = StrokeJoin.Round)
        fun line(x1: Float, y1: Float, x2: Float, y2: Float) = drawLine(
            color, Offset(w * x1, h * y1), Offset(w * x2, h * y2), strokeWidth, StrokeCap.Round,
        )
        fun dot(y: Float) = drawCircle(color, radius = strokeWidth * 0.63f, center = Offset(w * 0.5f, h * y))

        if (type == ToastType.WARNING) {
            val triangle = Path().apply {
                moveTo(w * 0.50f, h * 0.13f)
                lineTo(w * 0.92f, h * 0.84f)
                lineTo(w * 0.08f, h * 0.84f)
                close()
            }
            drawPath(triangle, color, style = stroke)
            line(0.5f, 0.43f, 0.5f, 0.59f)
            dot(0.71f)
        } else {
            drawCircle(color, radius = w * 0.39f, style = stroke)
            when (type) {
                ToastType.SUCCESS -> {
                    line(0.29f, 0.5f, 0.45f, 0.65f)
                    line(0.45f, 0.65f, 0.71f, 0.37f)
                }
                ToastType.ERROR -> {
                    line(0.35f, 0.35f, 0.65f, 0.65f)
                    line(0.65f, 0.35f, 0.35f, 0.65f)
                }
                else -> {
                    dot(0.33f)
                    line(0.5f, 0.46f, 0.5f, 0.68f)
                }
            }
        }
    }
}
