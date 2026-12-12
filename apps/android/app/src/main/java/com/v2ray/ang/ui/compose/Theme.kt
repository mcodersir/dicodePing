package com.v2ray.ang.ui.compose

import android.app.Activity
import android.os.Build
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Shapes
import androidx.compose.ui.unit.dp
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.material3.Typography
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.intl.Locale
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.sp
import androidx.core.view.WindowCompat
import com.v2ray.ang.AppConfig
import com.v2ray.ang.handler.MmkvManager
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

private val LightColor = lightColorScheme(
    primary = Color(0xFF202832), onPrimary = Color.White,
    primaryContainer = Color(0xFFE3E7EC), onPrimaryContainer = Color(0xFF11171D),
    secondary = Color(0xFF667381), onSecondary = Color.White,
    secondaryContainer = Color(0xFFE7EBEF), onSecondaryContainer = Color(0xFF1D252E),
    tertiary = Color(0xFF087C5D), onTertiary = Color.White,
    tertiaryContainer = Color(0xFFC5F2E2), onTertiaryContainer = Color(0xFF002118),
    error = Color(0xFFB3263E), errorContainer = Color(0xFFFFD9DE),
    onError = Color.White, onErrorContainer = Color(0xFF41000D),
    background = Color(0xFFF5F6F8), onBackground = Color(0xFF151A20),
    surface = Color(0xFFFAFBFC), onSurface = Color(0xFF151A20),
    surfaceVariant = Color(0xFFE7EBEF), onSurfaceVariant = Color(0xFF56616D),
    outline = Color(0xFF7A8693), outlineVariant = Color(0xFFD8DDE3),
    inverseSurface = Color(0xFF20272F), inverseOnSurface = Color(0xFFF2F4F7),
    inversePrimary = Color(0xFFC6CED7), scrim = Color.Black,
    surfaceTint = Color(0xFF202832), surfaceContainerLowest = Color.White,
    surfaceContainerLow = Color(0xFFF0F2F5), surfaceContainer = Color(0xFFECEFF2),
    surfaceContainerHigh = Color(0xFFE5E9ED), surfaceContainerHighest = Color(0xFFDDE2E7),
)

private val DarkColor = darkColorScheme(
    primary = Color(0xFFD7DDE5), onPrimary = Color(0xFF111820),
    primaryContainer = Color(0xFF28323D), onPrimaryContainer = Color(0xFFE9EDF2),
    secondary = Color(0xFF9AA6B4), onSecondary = Color(0xFF172029),
    secondaryContainer = Color(0xFF26313B), onSecondaryContainer = Color(0xFFDCE2E8),
    tertiary = Color(0xFF52D6A3), onTertiary = Color(0xFF003827),
    tertiaryContainer = Color(0xFF07513D), onTertiaryContainer = Color(0xFFB9F2DD),
    error = Color(0xFFFFB2BC), errorContainer = Color(0xFF8C1028),
    onError = Color(0xFF650018), onErrorContainer = Color(0xFFFFD9DE),
    background = Color(0xFF0B0F14), onBackground = Color(0xFFF2F4F7),
    surface = Color(0xFF10161D), onSurface = Color(0xFFF2F4F7),
    surfaceVariant = Color(0xFF252E38), onSurfaceVariant = Color(0xFFADB7C2),
    outline = Color(0xFF7E8996), outlineVariant = Color(0xFF27313D),
    inverseSurface = Color(0xFFE5E9ED), inverseOnSurface = Color(0xFF1B222A),
    inversePrimary = Color(0xFF4C5966), scrim = Color.Black,
    surfaceTint = Color(0xFFD7DDE5), surfaceContainerLowest = Color(0xFF080B0F),
    surfaceContainerLow = Color(0xFF0D1218), surfaceContainer = Color(0xFF11171E),
    surfaceContainerHigh = Color(0xFF151C24), surfaceContainerHighest = Color(0xFF1A222C),
)

private val DarkGlass = DarkColor.copy(
    background = Color(0xFF202020), onBackground = Color(0xFFFAFAFA),
    surface = Color(0xFF252525), onSurface = Color(0xFFFAFAFA),
    primary = Color(0xFFF7F7F7), onPrimary = Color(0xFF1C1C1C),
    secondary = Color(0xFFD6D6D6), onSecondary = Color(0xFF141414),
    tertiary = Color(0xFFE2E2E2), onTertiary = Color(0xFF141414),
    primaryContainer = Color(0xFF333333), onPrimaryContainer = Color(0xFFDEDEDE),
    secondaryContainer = Color(0xFF343434), onSecondaryContainer = Color(0xFFE0E0E0),
    surfaceVariant = Color(0xFF2F2F2F), onSurfaceVariant = Color(0xFFD4D4D4),
    outline = Color(0xFF959595), outlineVariant = Color(0xFF494949),
    surfaceTint = Color(0xFFCDCDCD), surfaceContainer = Color(0xFF222222),
    surfaceContainerLowest = Color(0xFF141414), surfaceContainerLow = Color(0xFF1B1B1B),
    surfaceContainerHigh = Color(0xFF2A2A2A), surfaceContainerHighest = Color(0xFF323232),
)

private val LightGlass = LightColor.copy(
    background = Color(0xFFEEEEEE), onBackground = Color(0xFF181818),
    surface = Color(0xFFFAFAFA), onSurface = Color(0xFF181818),
    primary = Color(0xFF252525), onPrimary = Color.White,
    secondary = Color(0xFF454545), onSecondary = Color.White,
    tertiary = Color(0xFF535353), onTertiary = Color.White,
    primaryContainer = Color(0xFFE5E5E5), onPrimaryContainer = Color(0xFF313131),
    secondaryContainer = Color(0xFFE7E7E7), onSecondaryContainer = Color(0xFF393939),
    surfaceVariant = Color(0xFFE7E7E7), onSurfaceVariant = Color(0xFF414141),
    outline = Color(0xFF6E6E6E), outlineVariant = Color(0xFFCFCFCF),
    surfaceTint = Color(0xFF717171), surfaceContainer = Color(0xFFECECEC),
    surfaceContainerLowest = Color.White, surfaceContainerLow = Color(0xFFF5F5F5),
    surfaceContainerHigh = Color(0xFFE5E5E5), surfaceContainerHighest = Color(0xFFDFDFDF),
)

private val GlassShapes = Shapes(
    extraSmall = RoundedCornerShape(6.dp), small = RoundedCornerShape(10.dp),
    medium = RoundedCornerShape(16.dp), large = RoundedCornerShape(22.dp),
    extraLarge = RoundedCornerShape(28.dp),
)

// Semantic Colors
val colorPing = Color(0xFF22A878)
val colorPingRed = Color(0xFFE45D70)
val colorConfigType = Color(0xFF8E99A6)
val colorFabActive = Color(0xFF52D6A3)
val colorFabInactiveLight = Color(0xFF202832)
val colorFabInactiveDark = Color(0xFFD7DDE5)
val dividerColorLight = Color(0xFFE0E0E0) // Light Gray
val dividerColorDark = Color(0xFF424242) // Dark Gray

private data class GlassPalette(val tint: Color, val glow: Color, val shade: Color)

/** The default palette deliberately preserves the v5.1.2 Liquid Glass appearance. */
private fun GlassScene.palette(dark: Boolean): GlassPalette? = when (this) {
    GlassScene.Default -> null
    GlassScene.Light -> if (dark) GlassPalette(Color(0xFF40434A), Color(0xFF484B53), Color(0xFF303238))
        else GlassPalette(Color(0xFFE9F0F6), Color(0xFFFFFFFF), Color(0xFFEAF2FA))
    GlassScene.Aquatic -> if (dark) GlassPalette(Color(0xFF123948), Color(0xFF284650), Color(0xFF203643))
        else GlassPalette(Color(0xFFBDEBF0), Color(0xFFECFCFD), Color(0xFFD8F1F4))
    GlassScene.Desert -> if (dark) GlassPalette(Color(0xFF51371F), Color(0xFF4C3B2E), Color(0xFF372D26))
        else GlassPalette(Color(0xFFEBD0A3), Color(0xFFFFF8E8), Color(0xFFF3E7CF))
    GlassScene.Dusk -> if (dark) GlassPalette(Color(0xFF4A2842), Color(0xFF483446), Color(0xFF342733))
        else GlassPalette(Color(0xFFE6BDD8), Color(0xFFFFF2FA), Color(0xFFEEDDEA))
    GlassScene.NightSky -> if (dark) GlassPalette(Color(0xFF28355B), Color(0xFF303A53), Color(0xFF232C3F))
        else GlassPalette(Color(0xFFBECAE9), Color(0xFFF3F5FF), Color(0xFFD9E2FA))
}

internal fun sceneColors(scene: GlassScene, dark: Boolean): androidx.compose.material3.ColorScheme {
    val base = if (dark) DarkGlass else LightGlass
    val palette = scene.palette(dark) ?: return base
    // Tint only surfaces. Text, interactive foregrounds and severity colors retain contrast.
    fun shade(color: Color) = lerp(color, palette.tint, if (dark) 0.6f else 0.48f)
    return base.copy(
        background = shade(base.background), surface = shade(base.surface),
        surfaceVariant = shade(base.surfaceVariant), outlineVariant = shade(base.outlineVariant),
        surfaceContainer = shade(base.surfaceContainer), surfaceContainerLow = shade(base.surfaceContainerLow),
        surfaceContainerLowest = shade(base.surfaceContainerLowest), surfaceContainerHigh = shade(base.surfaceContainerHigh),
        surfaceContainerHighest = shade(base.surfaceContainerHighest), primaryContainer = shade(base.primaryContainer),
        secondaryContainer = shade(base.secondaryContainer),
    )
}

internal val LocalGlassScene = compositionLocalOf { GlassScene.Default }

internal fun GlassScene.backdropColors(dark: Boolean): Pair<Color, Color> {
    val palette = palette(dark)
    if (palette != null) return palette.glow to palette.shade
    return if (dark) Color(0xFF343434) to Color(0xFF292929) else Color(0xFFFAFAFA) to Color(0xFFDFDFDF)
}

object ThemeManager {
    private const val AppearanceKey = "dicode-appearance-style"

    private fun storedAppearance(): GlassScene {
        val raw = MmkvManager.decodeSettingsString(AppearanceKey, "")
        val scene = GlassScene.fromStored(raw)
        // The old 'glass' value remains the default ID. Migrate only the retired Classic value,
        // never reset language, light/dark mode or preferences not owned by this selector.
        if (raw == "classic") MmkvManager.encodeSettings(AppearanceKey, scene.key)
        return scene
    }

    private val _appearanceStyle = MutableStateFlow(storedAppearance())
    val appearanceStyle: StateFlow<GlassScene> = _appearanceStyle.asStateFlow()

    fun setGlassScene(scene: GlassScene) {
        MmkvManager.encodeSettings(AppearanceKey, scene.key)
        _appearanceStyle.value = scene
    }

    private val _themeMode = MutableStateFlow(
        MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT, "0") ?: "0"
    )
    val themeMode: StateFlow<String> = _themeMode.asStateFlow()

    fun setThemeMode(mode: String) {
        MmkvManager.encodeSettings(AppConfig.PREF_UI_MODE_NIGHT, mode)
        _themeMode.value = mode
    }

    fun refresh() {
        _appearanceStyle.value = storedAppearance()
        _themeMode.value =
            MmkvManager.decodeSettingsString(AppConfig.PREF_UI_MODE_NIGHT, "0") ?: "0"
    }
}

@Composable
fun resolveDarkTheme(): Boolean {
    val mode by ThemeManager.themeMode.collectAsState()
    return when (mode) {
        "1" -> false
        "2" -> true
        else -> isSystemInDarkTheme()
    }
}

val LocalDarkTheme = compositionLocalOf { false }
val LocalGlassAppearance = compositionLocalOf { false }

private val VazirmatnFamily = FontFamily(
    Font(com.v2ray.ang.R.font.vazirmatn_regular, FontWeight.Normal),
    Font(com.v2ray.ang.R.font.vazirmatn_medium, FontWeight.Medium),
    Font(com.v2ray.ang.R.font.vazirmatn_bold, FontWeight.Bold),
)

private val OpenSansFamily = FontFamily(
    Font(com.v2ray.ang.R.font.open_sans_variable, FontWeight.Normal),
    Font(com.v2ray.ang.R.font.open_sans_variable, FontWeight.Medium),
    Font(com.v2ray.ang.R.font.open_sans_variable, FontWeight.Bold),
)

private fun appStyle(
    size: Int,
    family: FontFamily,
    weight: FontWeight = FontWeight.Normal,
    sizeAdjustment: Int = 0,
) = TextStyle(
    fontFamily = family,
    fontWeight = weight,
    fontSize = (size + sizeAdjustment).sp,
    lineHeight = (size + sizeAdjustment + 7).sp,
)

private fun dicodeTypography(family: FontFamily, adjustment: Int) = Typography(
    displayLarge = appStyle(54, family, FontWeight.Bold, adjustment), displayMedium = appStyle(44, family, FontWeight.Bold, adjustment), displaySmall = appStyle(34, family, FontWeight.Bold, adjustment),
    headlineLarge = appStyle(30, family, FontWeight.Bold, adjustment), headlineMedium = appStyle(26, family, FontWeight.Bold, adjustment), headlineSmall = appStyle(22, family, FontWeight.Bold, adjustment),
    titleLarge = appStyle(20, family, FontWeight.Bold, adjustment), titleMedium = appStyle(16, family, FontWeight.Medium, adjustment), titleSmall = appStyle(14, family, FontWeight.Medium, adjustment),
    bodyLarge = appStyle(16, family, sizeAdjustment = adjustment), bodyMedium = appStyle(14, family, sizeAdjustment = adjustment), bodySmall = appStyle(12, family, sizeAdjustment = adjustment),
    labelLarge = appStyle(14, family, FontWeight.Medium, adjustment), labelMedium = appStyle(12, family, FontWeight.Medium, adjustment), labelSmall = appStyle(10, family, FontWeight.Medium, adjustment),
)

@Composable
fun AppTheme(
    darkTheme: Boolean = resolveDarkTheme(),
    content: @Composable () -> Unit
) {
    val scene by ThemeManager.appearanceStyle.collectAsState()
    val appFontScale by MmkvManager.appFontScale.collectAsState()
    val baseDensity = LocalDensity.current
    val scaledDensity = remember(baseDensity, appFontScale) {
        Density(baseDensity.density, baseDensity.fontScale * appFontScale)
    }
    val colorScheme = androidx.compose.runtime.remember(scene, darkTheme) { sceneColors(scene, darkTheme) }
    val snackbarController = rememberAppSnackbarController()
    val isPersian = Locale.current.language.equals("fa", ignoreCase = true)
    val typography = dicodeTypography(
        family = if (isPersian) VazirmatnFamily else OpenSansFamily,
        adjustment = if (isPersian) 0 else 1,
    )

    val view = LocalView.current
    val hostWindow = (view.context as? Activity)?.window
    if (!view.isInEditMode) {
        SideEffect {
            val window = hostWindow ?: return@SideEffect
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                window.isNavigationBarContrastEnforced = false
            }
            WindowCompat.getInsetsController(window, view).apply {
                isAppearanceLightStatusBars = !darkTheme
                isAppearanceLightNavigationBars = !darkTheme
            }
        }
    }

    val glassBackdropState = dev.chrisbanes.haze.rememberHazeState()
    CompositionLocalProvider(
        LocalDensity provides scaledDensity,
        LocalGlassBackdrop provides glassBackdropState,
        LocalGlassScene provides scene,
        LocalDarkTheme provides darkTheme,
        LocalGlassAppearance provides true,
        LocalAppSnackbar provides snackbarController
    ) {
        MaterialTheme(
            colorScheme = colorScheme,
            typography = typography,
            shapes = GlassShapes,
        ) {
            Box(modifier = Modifier.fillMaxSize()) {
                GlassBackdrop()
                AppSnackbarBridge(controller = snackbarController)
                CompositionLocalProvider(LocalContentColor provides colorScheme.onBackground, content = content)
                AppSnackbarHost(hostState = snackbarController.hostState)
            }
        }
    }
}
