package com.v2ray.ang.ui.main

import android.content.res.Configuration
import android.os.LocaleList
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.enums.Language
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.compose.GlassScene
import com.v2ray.ang.ui.compose.SettingsSwitchItem
import com.v2ray.ang.ui.compose.ThemeManager
import com.v2ray.ang.ui.compose.sceneColors

internal const val APPEARANCE_SETUP_503 = "dicode_appearance_setup_503"
internal const val ONBOARDING_514 = "dicode_onboarding_514"

internal enum class OnboardingModule(val key: String, val title: Int, val description: Int, val icon: Int) {
    Ads(ConnectionAdBlock.SETTING, R.string.connection_modules_ad_block_title, R.string.onboarding_ads_example, R.drawable.ic_outline_filter_alt_24),
    Trackers(ConnectionAdBlock.TRACKERS_SETTING, R.string.connection_modules_trackers_title, R.string.onboarding_trackers_example, R.drawable.ic_privacy_24dp),
    Quic(ConnectionAdBlock.UDP443_SETTING, R.string.connection_modules_udp443_title, R.string.onboarding_udp_example, R.drawable.ic_sanctions_blocked_24dp),
    AutoCheck(AutoConnectionCheckSettings.KEY, R.string.dicode_auto_connection_check, R.string.onboarding_check_example, R.drawable.ic_fab_check),
}

internal fun onboardingModuleChanges(original: List<Boolean>, chosen: List<Boolean>): Map<String, Boolean> =
    OnboardingModule.entries.mapIndexedNotNull { i, module ->
        chosen[i].takeIf { it != original[i] }?.let { module.key to it }
    }.toMap()

internal data class OnboardingChoices(
    val language: String?,
    val theme: String?,
    val scene: GlassScene?,
    val modules: Map<String, Boolean>,
)

@Composable
internal fun AppearanceSetup(onComplete: (OnboardingChoices?) -> Unit) {
    val oldLanguage = remember { Language.fromCode(MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE) ?: "auto") }
    val oldTheme = remember { MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT) ?: "0" }
    val oldScene = remember { ThemeManager.appearanceStyle.value }
    val oldModules = remember { OnboardingModule.entries.map { MmkvManager.decodeSettingsBool(it.key, false) } }
    var languageCode by rememberSaveable { mutableStateOf(oldLanguage.code) }
    var theme by rememberSaveable { mutableStateOf(oldTheme) }
    var sceneKey by rememberSaveable { mutableStateOf(oldScene.key) }
    var moduleSelection by rememberSaveable {
        mutableStateOf(ArrayList(oldModules))
    }
    var step by rememberSaveable { mutableIntStateOf(1) }
    val language = Language.fromCode(languageCode)
    val selectedScene = GlassScene.fromStored(sceneKey)
    val context = LocalContext.current
    val currentConfiguration = LocalConfiguration.current
    val systemLocales = android.content.res.Resources.getSystem().configuration.locales
    val targetLocales = language.locale?.let { LocaleList(it) } ?: systemLocales
    val configuration = remember(currentConfiguration, targetLocales) {
        Configuration(currentConfiguration).apply { setLocales(targetLocales) }
    }
    val previewContext = remember(context, configuration) { context.createConfigurationContext(configuration) }
    val rtl = configuration.layoutDirection == android.view.View.LAYOUT_DIRECTION_RTL
    val dark = when (theme) {
        "1" -> false
        "2" -> true
        else -> isSystemInDarkTheme()
    }

    BackHandler(enabled = step == 2) { step = 1 }
    CompositionLocalProvider(
        LocalContext provides previewContext,
        LocalConfiguration provides configuration,
        LocalLayoutDirection provides if (rtl) LayoutDirection.Rtl else LayoutDirection.Ltr,
    ) {
        MaterialTheme(colorScheme = sceneColors(selectedScene, dark)) {
            Surface(Modifier.fillMaxSize()) {
                Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 16.dp, vertical = 10.dp)) {
                    Text(stringResource(R.string.onboarding_step, step), style = MaterialTheme.typography.labelLarge)
                    Text(
                        stringResource(if (step == 1) R.string.onboarding_appearance else R.string.onboarding_modules),
                        style = MaterialTheme.typography.headlineSmall,
                        modifier = Modifier.padding(vertical = 8.dp),
                    )
                    key(step) {
                        Column(
                            Modifier.weight(1f).fillMaxWidth().verticalScroll(rememberScrollState()),
                            verticalArrangement = Arrangement.spacedBy(10.dp),
                        ) {
                            if (step == 1) {
                                OnboardingLanguagePicker(language, onSelect = { languageCode = it.code })
                                Text(stringResource(R.string.title_pref_ui_mode_night), style = MaterialTheme.typography.titleSmall)
                                Row(
                                    Modifier.fillMaxWidth().selectableGroup(),
                                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                                ) {
                                    listOf("0" to R.string.onboarding_system, "1" to R.string.onboarding_light, "2" to R.string.onboarding_dark)
                                        .forEach { (value, label) ->
                                            FilterChip(
                                                selected = theme == value, onClick = { theme = value },
                                                label = { Text(stringResource(label)) },
                                                modifier = Modifier.weight(1f),
                                            )
                                        }
                                }
                                Text(stringResource(R.string.dicode_glass_scene_title), style = MaterialTheme.typography.titleSmall)
                                SceneGrid(selectedScene, dark) { sceneKey = it.key }
                            } else {
                                Text(stringResource(R.string.onboarding_modules_intro), color = MaterialTheme.colorScheme.onSurfaceVariant)
                                OnboardingModule.entries.forEachIndexed { index, module ->
                                    Surface(
                                        color = MaterialTheme.colorScheme.surfaceContainerLow,
                                        shape = MaterialTheme.shapes.large,
                                    ) {
                                        SettingsSwitchItem(
                                            icon = painterResource(module.icon),
                                            title = stringResource(module.title),
                                            summary = stringResource(module.description),
                                            checked = moduleSelection[index],
                                            modifier = Modifier.testTag("onboarding-module-${module.name}"),
                                            onCheckedChange = { value ->
                                                moduleSelection = ArrayList(moduleSelection).apply { set(index, value) }
                                            },
                                        )
                                    }
                                }
                                Text(
                                    stringResource(R.string.onboarding_gps_info),
                                    style = MaterialTheme.typography.bodyMedium,
                                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    modifier = Modifier.padding(vertical = 4.dp),
                                )
                            }
                        }
                    }
                    Button(
                        onClick = {
                            if (step == 1) step = 2 else onComplete(OnboardingChoices(
                                language = languageCode.takeIf { it != oldLanguage.code },
                                theme = theme.takeIf { it != oldTheme },
                                scene = selectedScene.takeIf { it != oldScene },
                                modules = onboardingModuleChanges(oldModules, moduleSelection),
                            ))
                        },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp).testTag("onboarding-next"),
                    ) { Text(stringResource(if (step == 1) R.string.onboarding_continue else R.string.onboarding_done)) }
                    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                        if (step == 2) TextButton(onClick = { step = 1 }) { Text(stringResource(R.string.onboarding_back)) }
                        TextButton(onClick = { onComplete(null) }, modifier = Modifier.testTag("onboarding-keep")) { Text(stringResource(R.string.onboarding_keep_settings)) }
                    }
                }
            }
        }
    }
}

@Composable
private fun OnboardingLanguagePicker(selected: Language, onSelect: (Language) -> Unit) {
    val names = stringArrayResource(R.array.language_select)
    val codes = stringArrayResource(R.array.language_select_value)
    val entries = codes.zip(names).map { (code, name) ->
        val language = Language.fromCode(code)
        language to if (language == Language.AUTO) stringResource(R.string.onboarding_system) else name
    }
    var open by remember { mutableStateOf(false) }
    val selectedLabel = entries.firstOrNull { it.first == selected }?.second ?: selected.code
    Text(stringResource(R.string.onboarding_language), style = MaterialTheme.typography.titleSmall)
    Box {
        OutlinedButton(onClick = { open = true }, modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp).testTag("onboarding-language")) {
            LanguageLabel(selected, selectedLabel, Modifier.weight(1f))
            Icon(painterResource(R.drawable.ic_expand_more_24dp), contentDescription = null)
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }, modifier = Modifier.heightIn(max = 320.dp)) {
            entries.forEach { (language, name) ->
                DropdownMenuItem(
                    text = { LanguageLabel(language, name) },
                    modifier = Modifier.testTag("onboarding-language-${language.code}")
                        .semantics { this.selected = language == selected },
                    trailingIcon = if (language == selected) {
                        { Icon(painterResource(R.drawable.ic_action_done), contentDescription = null) }
                    } else null,
                    onClick = { open = false; onSelect(language) },
                )
            }
        }
    }
}

@Composable
private fun LanguageLabel(language: Language, name: String, modifier: Modifier = Modifier) {
    val flag = when (language) {
        Language.ENGLISH -> "🇬🇧"
        Language.CHINA -> "🇨🇳"
        Language.TRADITIONAL_CHINESE -> "🇹🇼"
        Language.VIETNAMESE -> "🇻🇳"
        Language.RUSSIAN -> "🇷🇺"
        Language.PERSIAN, Language.BAKHTIARI -> "🇮🇷"
        Language.TURKISH -> "🇹🇷"
        Language.PASHTO -> "🇦🇫"
        Language.JAPANESE -> "🇯🇵"
        Language.BANGLA -> "🇧🇩"
        else -> "🌐"
    }
    Row(modifier, horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(flag)
        Text(name, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
        Text(
            language.languageTag.ifBlank { "AUTO" },
            style = MaterialTheme.typography.labelMedium.copy(textDirection = TextDirection.Ltr),
        )
    }
}

@Composable
private fun SceneGrid(selected: GlassScene, dark: Boolean, onSelect: (GlassScene) -> Unit) {
    Column(Modifier.selectableGroup(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        GlassScene.entries.chunked(2).forEach { pair ->
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                pair.forEach { scene ->
                    val colors = sceneColors(scene, dark)
                    OutlinedCard(
                        Modifier.weight(1f).selectable(scene == selected, role = Role.RadioButton, onClick = { onSelect(scene) }),
                        colors = CardDefaults.outlinedCardColors(containerColor = colors.surfaceContainer, contentColor = colors.onSurface),
                    ) {
                        Row(
                            Modifier.fillMaxWidth().heightIn(min = 48.dp).padding(horizontal = 6.dp),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected = scene == selected, onClick = null, modifier = Modifier.size(36.dp))
                            Text(stringResource(scene.title), style = MaterialTheme.typography.labelLarge)
                        }
                        Box(Modifier.fillMaxWidth().height(5.dp).background(colors.outlineVariant))
                    }
                }
                if (pair.size == 1) Spacer(Modifier.weight(1f))
            }
        }
    }
}
