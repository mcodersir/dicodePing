package com.v2ray.ang.ui.settings

import android.content.Context
import android.content.Intent
import android.location.Criteria
import android.location.Location
import android.location.LocationManager
import android.location.provider.ProviderProperties
import android.os.Build
import android.os.SystemClock
import android.provider.Settings
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.SettingsMenuItem
import kotlinx.coroutines.delay

private class AndroidMockGpsBackend(context: Context) : MockGpsBackend {
    private val manager by lazy { checkNotNull(context.getSystemService(LocationManager::class.java)) }
    private val provider = LocationManager.GPS_PROVIDER

    @Suppress("DEPRECATION")
    override fun install() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            manager.addTestProvider(
                provider,
                ProviderProperties.Builder()
                    .setHasSatelliteRequirement(true)
                    .setPowerUsage(ProviderProperties.POWER_USAGE_LOW)
                    .setAccuracy(ProviderProperties.ACCURACY_FINE)
                    .build(),
            )
        } else {
            manager.addTestProvider(provider, false, true, false, false, false, false, false,
                Criteria.POWER_LOW, Criteria.ACCURACY_FINE)
        }
    }

    override fun publish(point: MockGpsPoint) {
        manager.setTestProviderEnabled(provider, true)
        val location = Location(provider).apply {
            latitude = point.latitude
            longitude = point.longitude
            accuracy = 8f
            time = System.currentTimeMillis()
            elapsedRealtimeNanos = SystemClock.elapsedRealtimeNanos()
        }
        manager.setTestProviderLocation(provider, location)
    }

    override fun remove() = manager.removeTestProvider(provider)
}

@Composable
internal fun MockLocationPreference(icon: Painter? = null, summary: String? = null) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    var show by remember { mutableStateOf(false) }
    var latitude by remember { mutableStateOf("") }
    var longitude by remember { mutableStateOf("") }
    var status by remember { mutableStateOf<MockGpsSession.Result?>(null) }
    var showPresets by remember { mutableStateOf(false) }
    var presetQuery by remember { mutableStateOf("") }
    val locale = LocalConfiguration.current.locales[0]
    val persian = locale.language == "fa"
    var duration by remember { mutableStateOf(MockGpsDuration.default) }
    var durationMenu by remember { mutableStateOf(false) }
    var remainingSeconds by remember { mutableStateOf(0L) }
    var invalid by remember { mutableStateOf(false) }
    var unavailableSettings by remember { mutableStateOf(false) }
    val session = remember(context.applicationContext) {
        MockGpsSession(AndroidMockGpsBackend(context.applicationContext), SystemClock::elapsedRealtime)
    }
    val active = status == MockGpsSession.Result.Started
    val cleanupRequired = status == MockGpsSession.Result.CleanupRequired
    val stop = {
        status = session.stop()
        remainingSeconds = 0L
    }

    DisposableEffect(owner, session) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_STOP && (status == MockGpsSession.Result.Started ||
                    status == MockGpsSession.Result.CleanupRequired)) stop()
        }
        owner.lifecycle.addObserver(observer)
        onDispose {
            owner.lifecycle.removeObserver(observer)
            session.stop()
        }
    }

    LaunchedEffect(session, active) {
        if (!active) return@LaunchedEffect
        while (status == MockGpsSession.Result.Started) {
            delay(session.remainingMillis().coerceIn(1L, 1_000L))
            // A lifecycle stop can run while suspended; do not overwrite its result.
            if (status != MockGpsSession.Result.Started) break
            status = session.refresh()
            remainingSeconds = session.remainingSeconds()
        }
    }

    SettingsMenuItem(
        title = stringResource(R.string.dicode_mock_gps_title),
        subtitle = summary ?: stringResource(R.string.dicode_mock_gps_summary),
        icon = icon,
        onClick = { show = true },
    )
    if (!show) return
    fun dismiss() {
        stop()
        if (status != MockGpsSession.Result.CleanupRequired) {
            show = false
            durationMenu = false
            showPresets = false
            presetQuery = ""
        }
    }

    GlassAlertDialog(
        onDismissRequest = ::dismiss,
        title = { Text(stringResource(R.string.dicode_mock_gps_title)) },
        text = {
            Column(
                Modifier.heightIn(max = 350.dp).verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                Text(stringResource(R.string.dicode_mock_gps_instructions))
                if (!active) {
                    TextButton(onClick = {
                        unavailableSettings = try {
                            context.startActivity(Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS))
                            false
                        } catch (_: RuntimeException) {
                            true
                        }
                    }) { Text(stringResource(R.string.dicode_mock_gps_open_developer)) }
                }
                if (!active && !cleanupRequired) {
                    val durationText = stringResource(R.string.dicode_mock_gps_duration_minutes, duration.minutes)
                    Box {
                        OutlinedButton(onClick = { durationMenu = true }) {
                            Text(stringResource(R.string.dicode_mock_gps_duration_label, durationText))
                        }
                        DropdownMenu(expanded = durationMenu, onDismissRequest = { durationMenu = false }) {
                            MockGpsDuration.entries.forEach { option ->
                                DropdownMenuItem(
                                    text = { Text(stringResource(R.string.dicode_mock_gps_duration_minutes, option.minutes)) },
                                    onClick = {
                                        duration = option
                                        durationMenu = false
                                    },
                                )
                            }
                        }
                    }
                    TextButton(onClick = { showPresets = !showPresets }) {
                        Text(stringResource(if (showPresets) R.string.dicode_mock_gps_hide_presets
                            else R.string.dicode_mock_gps_show_presets))
                    }
                    if (showPresets) {
                        OutlinedTextField(
                            value = presetQuery,
                            onValueChange = { presetQuery = it.take(64) },
                            modifier = Modifier.fillMaxWidth(),
                            label = { Text(stringResource(R.string.dicode_mock_gps_search_presets)) },
                            singleLine = true,
                        )
                        val results = remember(presetQuery) { GpsLocationPresets.search(presetQuery) }
                        if (results.isEmpty()) Text(stringResource(R.string.dicode_mock_gps_no_presets))
                        results.take(5).forEach { preset ->
                            TextButton(onClick = {
                                latitude = preset.latitude
                                longitude = preset.longitude
                                invalid = false
                                unavailableSettings = false
                                status = null
                                showPresets = false
                                presetQuery = ""
                            }) { Text(preset.label(persian)) }
                        }
                        if (results.size > 5) Text(stringResource(R.string.dicode_mock_gps_more_presets))
                    }
                }
                OutlinedTextField(
                    value = latitude,
                    onValueChange = { latitude = it.take(24); invalid = false },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text(stringResource(R.string.dicode_mock_gps_latitude)) },
                    singleLine = true,
                    enabled = !active && !cleanupRequired,
                    isError = invalid,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Ascii),
                )
                OutlinedTextField(
                    value = longitude,
                    onValueChange = { longitude = it.take(24); invalid = false },
                    modifier = Modifier.fillMaxWidth(),
                    label = { Text(stringResource(R.string.dicode_mock_gps_longitude)) },
                    singleLine = true,
                    enabled = !active && !cleanupRequired,
                    isError = invalid,
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Ascii),
                )
                val message = when {
                    invalid -> R.string.dicode_mock_gps_invalid
                    unavailableSettings -> R.string.dicode_mock_gps_no_settings
                    else -> when (status) {
                        MockGpsSession.Result.Started -> R.string.dicode_mock_gps_active
                        MockGpsSession.Result.Stopped -> R.string.dicode_mock_gps_stopped
                        MockGpsSession.Result.Expired -> R.string.dicode_mock_gps_expired
                        MockGpsSession.Result.SelectApp -> R.string.dicode_mock_gps_no_permission
                        MockGpsSession.Result.Unavailable -> R.string.dicode_mock_gps_unavailable
                        MockGpsSession.Result.CleanupRequired -> R.string.dicode_mock_gps_cleanup
                        null -> null
                    }
                }
                if (message != null) Text(stringResource(message),
                    color = if (invalid || cleanupRequired) MaterialTheme.colorScheme.error
                    else MaterialTheme.colorScheme.onSurface)
                if (active) {
                    val countdown = String.format(locale, "%d:%02d", remainingSeconds / 60, remainingSeconds % 60)
                    Text(
                        stringResource(R.string.dicode_mock_gps_remaining, countdown),
                        style = MaterialTheme.typography.titleMedium,
                    )
                }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                if (active || cleanupRequired) {
                    stop()
                } else {
                    val point = MockGpsPoint.parse(latitude, longitude)
                    invalid = point == null
                    unavailableSettings = false
                    if (point != null) {
                        status = session.start(point, duration)
                        remainingSeconds = session.remainingSeconds()
                    }
                }
            }) { Text(stringResource(if (active || cleanupRequired) R.string.dicode_mock_gps_stop
                    else R.string.dicode_mock_gps_start)) }
        },
        dismissButton = {
            TextButton(onClick = ::dismiss) { Text(stringResource(android.R.string.cancel)) }
        },
    )
}
