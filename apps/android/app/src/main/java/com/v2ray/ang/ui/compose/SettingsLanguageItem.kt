package com.v2ray.ang.ui.compose

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.enums.Language

private fun Language.visualMarker(): String = when (this) {
    // Region-specific choices or a clear primary cultural association. Use a neutral marker
    // for languages shared across countries rather than choosing a country for their speakers.
    Language.CHINA -> "🇨🇳"
    Language.TRADITIONAL_CHINESE -> "🇹🇼"
    Language.VIETNAMESE -> "🇻🇳"
    Language.JAPANESE -> "🇯🇵"
    Language.BAKHTIARI -> "🇮🇷"
    else -> "🌐"
}

private fun Language.displayCode(): String = languageTag.ifBlank { "AUTO" }

@Composable
internal fun AppLanguageRow(language: Language, nativeName: String, modifier: Modifier = Modifier) {
    val marker = language.visualMarker()
    Row(
        modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        // The native name and language code are the accessible label, not a country name.
        Row(Modifier.testTag("locale-marker-${if (marker == "🌐") "neutral" else "flag"}-${language.code}")) {
            Text(marker, modifier = Modifier.clearAndSetSemantics {})
        }
        Text(nativeName, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
        Text(language.displayCode(), style = MaterialTheme.typography.labelMedium.copy(textDirection = TextDirection.Ltr))
    }
}

@Composable
internal fun SettingsLanguageItem(selectedValue: String, onSelected: (String) -> Unit) {
    val title = stringResource(R.string.title_language)
    val systemLabel = stringResource(R.string.onboarding_system)
    val options = stringArrayResource(R.array.language_select_value).zip(stringArrayResource(R.array.language_select))
        .map { (code, name) ->
            val language = Language.fromCode(code)
            language to if (language == Language.AUTO) systemLabel else name
        }
    val selected = Language.fromCode(selectedValue)
    val current = options.find { it.first == selected }?.second ?: systemLabel
    var open by remember { mutableStateOf(false) }
    SettingsMenuItem(
        title = title,
        subtitle = "$current (\u2066${selected.displayCode()}\u2069)",
        modifier = Modifier.testTag("settings-language"),
        onClick = { open = true },
    )
    if (open) GlassAlertDialog(
        onDismissRequest = { open = false },
        title = { Text(title) },
        confirmButton = {},
        dismissButton = { TextButton(onClick = { open = false }) { Text(stringResource(R.string.action_cancel)) } },
        text = {
            Column(
                Modifier.heightIn(max = 360.dp).verticalScroll(rememberScrollState()).selectableGroup(),
            ) {
                options.forEach { (language, name) ->
                    val checked = language == selected
                    Row(
                        Modifier.fillMaxWidth().heightIn(min = 48.dp)
                            .testTag("settings-language-${language.code}")
                            .selectable(selected = checked, role = Role.RadioButton, onClick = {
                                open = false
                                if (!checked) onSelected(language.code)
                            })
                            .padding(horizontal = 4.dp),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        RadioButton(checked, onClick = null, colors = appRadioColors())
                        AppLanguageRow(language, name, Modifier.weight(1f))
                    }
                }
            }
        },
    )
}
