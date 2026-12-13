package com.v2ray.ang.ui.settings

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.RadioButton
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.painter.Painter
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.v2ray.ang.R
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.SettingsMenuItem
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext

@Composable
internal fun MockLocationPreference(icon: Painter? = null, summary: String? = null) {
    val context = LocalContext.current
    val owner = LocalLifecycleOwner.current
    val liveState by MockGpsController.state.collectAsState()
    var show by remember { mutableStateOf(false) }
    var selectedMode by remember {
        mutableStateOf(
            MockGpsMode.fromStored(runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_MODE) }.getOrNull())
        )
    }
    var latitude by remember {
        mutableStateOf(runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_LAT) }.getOrNull().orEmpty())
    }
    var longitude by remember {
        mutableStateOf(runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_LON) }.getOrNull().orEmpty())
    }
    var selectedLabel by remember {
        mutableStateOf(runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_LABEL) }.getOrNull().orEmpty())
    }
    var showPresets by remember { mutableStateOf(false) }
    var presetQuery by remember { mutableStateOf("") }
    val locale = LocalConfiguration.current.locales[0]
    val persian = locale.language == "fa"
    var invalid by remember { mutableStateOf(false) }
    var unavailableSettings by remember { mutableStateOf(false) }
    var showMap by remember { mutableStateOf(false) }
    var showSaved by remember { mutableStateOf(false) }
    var points by remember { mutableStateOf<GpsLabPoints?>(null) }
    var pointsRevision by remember { mutableIntStateOf(0) }
    var writeFailed by remember { mutableStateOf(false) }
    var mockAppSelected by remember { mutableStateOf(MockGpsController.isMockAppSelected(context)) }
    var locationGranted by remember {
        mutableStateOf(
            Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE ||
                ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) == PackageManager.PERMISSION_GRANTED ||
                ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_COARSE_LOCATION) == PackageManager.PERMISSION_GRANTED
        )
    }
    var pendingStartAfterPermission by remember { mutableStateOf(false) }
    val locationPermissionLauncher = rememberLauncherForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) { grants ->
        locationGranted = grants[Manifest.permission.ACCESS_FINE_LOCATION] == true ||
            grants[Manifest.permission.ACCESS_COARSE_LOCATION] == true
        if (locationGranted && pendingStartAfterPermission) {
            pendingStartAfterPermission = false
            if (selectedMode == MockGpsMode.EXIT_IP) {
                MockGpsController.startExitIpSync(context)
            } else {
                MockGpsPoint.parse(latitude, longitude)?.let { point ->
                    MockGpsController.startCustom(context, point, selectedLabel)
                }
            }
        } else {
            pendingStartAfterPermission = false
        }
    }
    val store = remember(context.applicationContext) { GpsLabStore(context.applicationContext) }
    val storageLock = remember { Mutex() }
    val scope = rememberCoroutineScope()
    LaunchedEffect(store) { points = withContext(Dispatchers.IO) { store.load() } }
    LaunchedEffect(liveState.point, liveState.mode) {
        if (liveState.mode == MockGpsMode.EXIT_IP && liveState.point != null) {
            latitude = GpsLabProjection.input(liveState.point!!.latitude)
            longitude = GpsLabProjection.input(liveState.point!!.longitude)
            selectedLabel = liveState.label
        }
    }
    val favorites = remember(points, pointsRevision) { points?.favorites.orEmpty() }
    val recents = remember(points, pointsRevision) { points?.recent.orEmpty() }
    fun savePoints() {
        val snapshot = points?.serialize() ?: return
        val expected = ++pointsRevision
        scope.launch {
            val result = storageLock.withLock {
                withContext(Dispatchers.IO) { store.save(GpsLabPoints.parse(snapshot)) }
            }
            if (pointsRevision == expected) writeFailed = !result
        }
    }
    fun select(point: MockGpsPoint, label: String = "") {
        latitude = GpsLabProjection.input(point.latitude)
        longitude = GpsLabProjection.input(point.longitude)
        selectedLabel = label
        invalid = false
        unavailableSettings = false
    }

    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event ->
            if (event == Lifecycle.Event.ON_RESUME) {
                mockAppSelected = MockGpsController.isMockAppSelected(context)
                if (liveState.enabled && liveState.mode == MockGpsMode.CUSTOM && liveState.point != null) {
                    MockGpsController.startCustom(context, liveState.point!!, liveState.label)
                }
            }
        }
        owner.lifecycle.addObserver(observer)
        onDispose { owner.lifecycle.removeObserver(observer) }
    }

    val itemSubtitle = when {
        liveState.enabled && liveState.result == MockGpsSession.Result.SelectApp ->
            stringResource(R.string.dicode_mock_gps_no_permission)
        liveState.enabled && liveState.syncingExitIp ->
            stringResource(R.string.dicode_mock_gps_syncing)
        liveState.enabled && liveState.point != null -> {
            val coords = liveState.point!!.labText()
            val detail = if (liveState.label.isNotBlank()) "${liveState.label} ($coords)" else coords
            stringResource(R.string.dicode_mock_gps_running_summary, detail)
        }
        else -> summary ?: stringResource(R.string.dicode_mock_gps_summary)
    }

    SettingsMenuItem(
        title = stringResource(R.string.dicode_mock_gps_title),
        subtitle = itemSubtitle,
        icon = icon,
        onClick = {
            mockAppSelected = MockGpsController.isMockAppSelected(context)
            show = true
        },
    )
    if (!show) return
    fun dismiss() {
        show = false
        showPresets = false
        showMap = false
        showSaved = false
        presetQuery = ""
    }

    GlassAlertDialog(
        onDismissRequest = ::dismiss,
        title = { Text(stringResource(R.string.dicode_mock_gps_title)) },
        text = {
            Column(
                Modifier.heightIn(max = 380.dp).verticalScroll(rememberScrollState()),
                verticalArrangement = Arrangement.spacedBy(8.dp),
            ) {
                LocalDeviceGpsCard(blockedByMock = liveState.enabled)
                Text(stringResource(R.string.dicode_mock_gps_mode_title), style = MaterialTheme.typography.titleSmall)
                Column(Modifier.fillMaxWidth().selectableGroup()) {
                    listOf(
                        MockGpsMode.EXIT_IP to R.string.dicode_mock_gps_mode_exit_ip,
                        MockGpsMode.CUSTOM to R.string.dicode_mock_gps_mode_custom,
                    ).forEach { (mode, labelRes) ->
                        Row(
                            Modifier
                                .fillMaxWidth()
                                .heightIn(min = 44.dp)
                                .selectable(
                                    selected = selectedMode == mode,
                                    role = Role.RadioButton,
                                    onClick = { selectedMode = mode },
                                ),
                            verticalAlignment = Alignment.CenterVertically,
                        ) {
                            RadioButton(selected = selectedMode == mode, onClick = null)
                            Spacer(Modifier.width(8.dp))
                            Text(stringResource(labelRes), style = MaterialTheme.typography.bodyMedium)
                        }
                    }
                }
                Text(stringResource(R.string.dicode_mock_gps_instructions), style = MaterialTheme.typography.bodySmall)
                if (!mockAppSelected || liveState.result == MockGpsSession.Result.SelectApp) {
                    Button(
                        onClick = {
                            unavailableSettings = try {
                                context.startActivity(Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS))
                                false
                            } catch (_: RuntimeException) {
                                true
                            }
                        },
                        modifier = Modifier.fillMaxWidth(),
                    ) {
                        Text(stringResource(R.string.dicode_mock_gps_open_developer))
                    }
                }
                if (selectedMode == MockGpsMode.EXIT_IP) {
                    Text(
                        stringResource(R.string.dicode_mock_gps_exit_ip_hint),
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                    if (liveState.enabled && liveState.mode == MockGpsMode.EXIT_IP) {
                        OutlinedButton(
                            onClick = { MockGpsController.syncWithExitIp(context) },
                            enabled = !liveState.syncingExitIp,
                        ) {
                            Text(stringResource(R.string.dicode_mock_gps_resync_now))
                        }
                    }
                } else {
                    val point = MockGpsPoint.parse(latitude, longitude)
                    TextButton(onClick = { showMap = !showMap }) {
                        Text(stringResource(if (showMap) R.string.gps_lab_hide_map else R.string.gps_lab_show_map))
                    }
                    if (showMap) {
                        val mapDescription = stringResource(R.string.gps_lab_map_hint)
                        Text(mapDescription, style = MaterialTheme.typography.bodySmall)
                        GpsLabMap(point, mapDescription, { select(it) }, Modifier.fillMaxWidth().padding(vertical = 3.dp))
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
                                MockGpsPoint.parse(preset.latitude, preset.longitude)?.let {
                                    select(it, preset.label(persian))
                                }
                                showPresets = false
                                presetQuery = ""
                            }) { Text(preset.label(persian)) }
                        }
                        if (results.size > 5) Text(stringResource(R.string.dicode_mock_gps_more_presets))
                    }
                    if (points != null) {
                        val label = if (point != null && favorites.any {
                                GpsLabProjection.input(it.latitude) == GpsLabProjection.input(point.latitude) &&
                                    GpsLabProjection.input(it.longitude) == GpsLabProjection.input(point.longitude)
                            }) R.string.gps_lab_remove_favorite else R.string.gps_lab_save_favorite
                        TextButton(onClick = {
                            if (point != null) {
                                points?.toggleFavorite(point)
                                savePoints()
                            }
                        }, enabled = point != null) { Text(stringResource(label)) }
                        TextButton(onClick = { showSaved = !showSaved }) {
                            Text(stringResource(if (showSaved) R.string.gps_lab_hide_saved else R.string.gps_lab_show_saved))
                        }
                        if (showSaved) {
                            Text(stringResource(R.string.gps_lab_favorites), style = MaterialTheme.typography.titleSmall)
                            if (favorites.isEmpty()) Text(stringResource(R.string.gps_lab_no_points))
                            favorites.forEach { saved ->
                                TextButton(onClick = { select(saved) }) { Text(saved.labText()) }
                            }
                            Text(stringResource(R.string.gps_lab_recent), style = MaterialTheme.typography.titleSmall)
                            if (recents.isEmpty()) Text(stringResource(R.string.gps_lab_no_points))
                            recents.forEach { saved ->
                                TextButton(onClick = { select(saved) }) { Text(saved.labText()) }
                            }
                            if (recents.isNotEmpty()) TextButton(onClick = {
                                points?.clearHistory()
                                savePoints()
                            }) { Text(stringResource(R.string.gps_lab_clear_history)) }
                        }
                    }
                    if (writeFailed) Text(stringResource(R.string.gps_lab_save_failed),
                        color = MaterialTheme.colorScheme.error)
                    OutlinedTextField(
                        value = latitude,
                        onValueChange = { latitude = it.take(24); invalid = false },
                        modifier = Modifier.fillMaxWidth(),
                        label = { Text(stringResource(R.string.dicode_mock_gps_latitude)) },
                        singleLine = true,
                        isError = invalid,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Ascii),
                    )
                    OutlinedTextField(
                        value = longitude,
                        onValueChange = { longitude = it.take(24); invalid = false },
                        modifier = Modifier.fillMaxWidth(),
                        label = { Text(stringResource(R.string.dicode_mock_gps_longitude)) },
                        singleLine = true,
                        isError = invalid,
                        keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Ascii),
                    )
                }
                val message = when {
                    invalid -> R.string.dicode_mock_gps_invalid
                    unavailableSettings -> R.string.dicode_mock_gps_no_settings
                    liveState.syncingExitIp -> R.string.dicode_mock_gps_syncing
                    liveState.exitIpSyncFailed -> R.string.dicode_mock_gps_sync_failed
                    liveState.enabled -> when (liveState.result) {
                        MockGpsSession.Result.SelectApp -> R.string.dicode_mock_gps_no_permission
                        MockGpsSession.Result.Unavailable -> R.string.dicode_mock_gps_unavailable
                        else -> R.string.dicode_mock_gps_active
                    }
                    liveState.result == MockGpsSession.Result.Stopped -> R.string.dicode_mock_gps_stopped
                    else -> null
                }
                if (message != null) {
                    Text(
                        stringResource(message),
                        color = if (invalid || liveState.exitIpSyncFailed || liveState.result == MockGpsSession.Result.SelectApp) {
                            MaterialTheme.colorScheme.error
                        } else {
                            MaterialTheme.colorScheme.primary
                        },
                    )
                }
                liveState.point?.takeIf { liveState.enabled }?.let { activePoint ->
                    val coords = activePoint.labText()
                    Text(
                        text = if (liveState.label.isNotBlank()) "${liveState.label} · $coords" else coords,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }
        },
        confirmButton = {
            TextButton(onClick = {
                if (liveState.enabled) {
                    MockGpsController.stop(context)
                } else {
                    mockAppSelected = MockGpsController.isMockAppSelected(context)
                    if (!mockAppSelected) {
                        MockGpsController.startCustom(context, MockGpsPoint.parse(latitude, longitude) ?: MockGpsPoint.create(35.6892, 51.3890)!!, selectedLabel)
                        return@TextButton
                    }
                    if (!locationGranted && Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                        pendingStartAfterPermission = true
                        locationPermissionLauncher.launch(
                            arrayOf(
                                Manifest.permission.ACCESS_FINE_LOCATION,
                                Manifest.permission.ACCESS_COARSE_LOCATION,
                            )
                        )
                        return@TextButton
                    }
                    if (selectedMode == MockGpsMode.EXIT_IP) {
                        MockGpsController.startExitIpSync(context)
                    } else {
                        val point = MockGpsPoint.parse(latitude, longitude)
                        invalid = point == null
                        unavailableSettings = false
                        if (point != null) {
                            MockGpsController.startCustom(context, point, selectedLabel)
                            points?.recordSuccessfulTest(point)
                            savePoints()
                        }
                    }
                }
            }) {
                Text(
                    stringResource(
                        if (liveState.enabled) R.string.dicode_mock_gps_stop else R.string.dicode_mock_gps_start
                    )
                )
            }
        },
        dismissButton = {
            TextButton(onClick = ::dismiss) { Text(stringResource(R.string.action_close)) }
        },
    )
}


private fun MockGpsPoint.labText() =
    "\u2066${GpsLabProjection.input(latitude)}, ${GpsLabProjection.input(longitude)}\u2069"
