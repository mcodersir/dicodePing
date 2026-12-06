package com.v2ray.ang.ui.compose

import androidx.compose.material3.CheckboxColors
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButtonColors
import androidx.compose.material3.RadioButtonDefaults
import androidx.compose.material3.SwitchColors
import androidx.compose.material3.SwitchDefaults
import androidx.compose.runtime.Composable

@Composable
internal fun appSwitchColors(classic: SwitchColors = SwitchDefaults.colors()): SwitchColors {
    if (!LocalGlassAppearance.current) return classic
    val scheme = MaterialTheme.colorScheme
    return SwitchDefaults.colors(
        checkedThumbColor = scheme.onPrimary,
        checkedTrackColor = scheme.primary,
        checkedBorderColor = scheme.primary,
        checkedIconColor = scheme.primary,
        uncheckedThumbColor = scheme.onSurfaceVariant,
        uncheckedTrackColor = scheme.surfaceContainerHigh,
        uncheckedBorderColor = scheme.outline,
        uncheckedIconColor = scheme.surface,
    )
}

@Composable
internal fun appCheckboxColors(classic: CheckboxColors = CheckboxDefaults.colors()): CheckboxColors {
    if (!LocalGlassAppearance.current) return classic
    val scheme = MaterialTheme.colorScheme
    return CheckboxDefaults.colors(
        checkedColor = scheme.primary,
        uncheckedColor = scheme.onSurfaceVariant,
        checkmarkColor = scheme.onPrimary,
    )
}

@Composable
internal fun appRadioColors(): RadioButtonColors {
    if (!LocalGlassAppearance.current) return RadioButtonDefaults.colors()
    val scheme = MaterialTheme.colorScheme
    return RadioButtonDefaults.colors(
        selectedColor = scheme.primary,
        unselectedColor = scheme.onSurfaceVariant,
    )
}
