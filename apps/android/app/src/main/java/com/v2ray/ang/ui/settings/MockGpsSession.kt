package com.v2ray.ang.ui.settings

import android.app.AppOpsManager
import android.content.Context
import android.location.Location
import android.location.LocationManager
import android.location.provider.ProviderProperties
import android.os.Build
import android.os.Process
import android.os.SystemClock
import com.v2ray.ang.core.AndroidModuleCatalogPolicy514
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SpeedtestManager
import com.v2ray.ang.service.MockGpsForegroundService
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** An explicitly user-entered test point. Nothing here reads location or writes it to storage. */
@ConsistentCopyVisibility
internal data class MockGpsPoint private constructor(val latitude: Double, val longitude: Double) {
    companion object {
        fun create(latitude: Double, longitude: Double): MockGpsPoint? =
            if (latitude in -90.0..90.0 && longitude in -180.0..180.0) MockGpsPoint(latitude, longitude) else null

        fun parse(latitude: String, longitude: String): MockGpsPoint? {
            val lat = parseDecimal(latitude) ?: return null
            val lon = parseDecimal(longitude) ?: return null
            if (lat !in -90.0..90.0 || lon !in -180.0..180.0) return null
            return MockGpsPoint(lat, lon)
        }

        private val decimal = Regex("""[+-]?(?:[0-9]+(?:[.][0-9]*)?|[.][0-9]+)""")

        private fun parseDecimal(input: String): Double? {
            val text = input.trim().map { char ->
                when (char) {
                    '٫' -> '.'
                    '−' -> '-'
                    else -> char.digitToIntOrNull()?.digitToChar() ?: char
                }
            }.joinToString("")
            return text.takeIf(decimal::matches)?.toDoubleOrNull()
        }
    }
}

internal interface MockGpsBackend {
    fun install()
    fun publish(point: MockGpsPoint)
    fun remove()
}

internal enum class MockGpsDuration(val minutes: Int) {
    OneMinute(1), FiveMinutes(5), FifteenMinutes(15);

    val millis: Long get() = minutes * 60_000L

    companion object {
        val default = FiveMinutes
    }
}

/** The owner must tick this foreground-only session and close it on lifecycle stop. */
internal class MockGpsSession(
    private val backend: MockGpsBackend,
    private val elapsedMillis: () -> Long,
) {
    enum class Result { Started, Stopped, Expired, SelectApp, Unavailable, CleanupRequired }

    private var installed = false
    private var currentPoint: MockGpsPoint? = null
    private var deadlineMillis: Long? = null

    fun remainingMillis(): Long = deadlineMillis?.let { (it - elapsedMillis()).coerceAtLeast(0L) } ?: 0L

    fun remainingSeconds(): Long = (remainingMillis() + 999L) / 1_000L

    /**
     * Only the user's foreground Start button calls this entry point. The catalog cannot grant
     * the developer setting: the LocationManager still enforces it at provider installation.
     * Cleanup remains independently callable even if eligibility changes.
     */
    fun startExplicitly(
        point: MockGpsPoint,
        duration: MockGpsDuration,
        isForeground: Boolean,
        catalog: AndroidModuleCatalogPolicy514 = AndroidModuleCatalogPolicy514.current,
    ): Result {
        if (!isForeground || !catalog.supportsDeveloperLocationFixture()) return Result.Unavailable
        return start(point, duration)
    }

    private fun start(point: MockGpsPoint, duration: MockGpsDuration): Result {
        if (installed) return Result.CleanupRequired
        return try {
            backend.install()
            installed = true
            currentPoint = point
            deadlineMillis = elapsedMillis() + duration.millis
            refresh()
        } catch (_: SecurityException) {
            Result.SelectApp
        } catch (_: RuntimeException) {
            Result.Unavailable
        }
    }

    fun refresh(): Result {
        val point = currentPoint ?: return Result.Stopped
        if (remainingMillis() == 0L) {
            val cleanup = stop()
            return if (cleanup == Result.Stopped) Result.Expired else cleanup
        }
        return try {
            backend.publish(point)
            Result.Started
        } catch (_: SecurityException) {
            val cleanup = stop()
            if (cleanup == Result.CleanupRequired) cleanup else Result.SelectApp
        } catch (_: RuntimeException) {
            val cleanup = stop()
            if (cleanup == Result.CleanupRequired) cleanup else Result.Unavailable
        }
    }

    fun stop(): Result {
        currentPoint = null
        deadlineMillis = null
        if (!installed) return Result.Stopped
        return try {
            backend.remove()
            installed = false
            Result.Stopped
        } catch (_: RuntimeException) {
            Result.CleanupRequired
        }
    }
}

internal enum class MockGpsMode(val prefValue: String) {
    CUSTOM("custom"),
    EXIT_IP("exit_ip");

    companion object {
        fun fromStored(value: String?): MockGpsMode =
            entries.firstOrNull { it.prefValue == value } ?: CUSTOM
    }
}

internal data class MockGpsLiveState(
    val enabled: Boolean = false,
    val active: Boolean = false,
    val mode: MockGpsMode = MockGpsMode.CUSTOM,
    val point: MockGpsPoint? = null,
    val label: String = "",
    val result: MockGpsSession.Result? = null,
    val syncingExitIp: Boolean = false,
    val exitIpSyncFailed: Boolean = false,
)

internal object MockGpsController {
    const val PREF_ENABLED = "pref_mock_gps_enabled"
    const val PREF_MODE = "pref_mock_gps_mode"
    const val PREF_LAT = "pref_mock_gps_lat"
    const val PREF_LON = "pref_mock_gps_lon"
    const val PREF_LABEL = "pref_mock_gps_label"

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private var loopJob: Job? = null
    private var syncJob: Job? = null
    private var testProviderInstalled = false

    private val _state = MutableStateFlow(MockGpsLiveState())
    val state: StateFlow<MockGpsLiveState> = _state.asStateFlow()

    fun currentPoint(): MockGpsPoint? = _state.value.takeIf { it.enabled }?.point

    fun restoreFromPreferences(context: Context) {
        val enabled = runCatching { MmkvManager.decodeSettingsBool(PREF_ENABLED, false) }.getOrDefault(false)
        val mode = MockGpsMode.fromStored(runCatching { MmkvManager.decodeSettingsString(PREF_MODE) }.getOrNull())
        val lat = runCatching { MmkvManager.decodeSettingsString(PREF_LAT) }.getOrNull().orEmpty()
        val lon = runCatching { MmkvManager.decodeSettingsString(PREF_LON) }.getOrNull().orEmpty()
        val label = runCatching { MmkvManager.decodeSettingsString(PREF_LABEL) }.getOrNull().orEmpty()
        val savedPoint = MockGpsPoint.parse(lat, lon)
        _state.value = MockGpsLiveState(
            enabled = enabled,
            active = enabled && savedPoint != null,
            mode = mode,
            point = savedPoint,
            label = label,
        )
        if (enabled) {
            if (mode == MockGpsMode.EXIT_IP) {
                syncWithExitIp(context)
            } else if (savedPoint != null) {
                startLoop(context.applicationContext, savedPoint)
            }
        }
    }

    fun startCustom(context: Context, point: MockGpsPoint, label: String = "") {
        val app = context.applicationContext
        syncJob?.cancel()
        if (!isMockAppSelected(app)) {
            runCatching { MmkvManager.encodeSettings(PREF_ENABLED, false) }
            _state.value = _state.value.copy(
                enabled = false,
                active = false,
                mode = MockGpsMode.CUSTOM,
                point = point,
                label = label,
                result = MockGpsSession.Result.SelectApp,
            )
            return
        }
        runCatching {
            MmkvManager.encodeSettings(PREF_ENABLED, true)
            MmkvManager.encodeSettings(PREF_MODE, MockGpsMode.CUSTOM.prefValue)
            MmkvManager.encodeSettings(PREF_LAT, GpsLabProjection.input(point.latitude))
            MmkvManager.encodeSettings(PREF_LON, GpsLabProjection.input(point.longitude))
            MmkvManager.encodeSettings(PREF_LABEL, label)
        }
        _state.value = MockGpsLiveState(
            enabled = true,
            active = true,
            mode = MockGpsMode.CUSTOM,
            point = point,
            label = label,
            result = MockGpsSession.Result.Started,
        )
        startLoop(app, point)
    }

    fun startExitIpSync(context: Context) {
        val app = context.applicationContext
        if (!isMockAppSelected(app)) {
            runCatching { MmkvManager.encodeSettings(PREF_ENABLED, false) }
            _state.value = _state.value.copy(
                enabled = false,
                active = false,
                mode = MockGpsMode.EXIT_IP,
                syncingExitIp = false,
                exitIpSyncFailed = false,
                result = MockGpsSession.Result.SelectApp,
            )
            return
        }
        runCatching {
            MmkvManager.encodeSettings(PREF_ENABLED, true)
            MmkvManager.encodeSettings(PREF_MODE, MockGpsMode.EXIT_IP.prefValue)
        }
        val previous = _state.value
        _state.value = previous.copy(
            enabled = true,
            mode = MockGpsMode.EXIT_IP,
            syncingExitIp = true,
            exitIpSyncFailed = false,
        )
        syncWithExitIp(app)
    }

    fun onVpnConnected(context: Context) {
        val enabled = runCatching { MmkvManager.decodeSettingsBool(PREF_ENABLED, false) }.getOrDefault(false)
        if (!enabled) return
        val mode = MockGpsMode.fromStored(runCatching { MmkvManager.decodeSettingsString(PREF_MODE) }.getOrNull())
        if (mode == MockGpsMode.EXIT_IP) {
            syncWithExitIp(context.applicationContext)
        } else {
            val lat = runCatching { MmkvManager.decodeSettingsString(PREF_LAT) }.getOrNull().orEmpty()
            val lon = runCatching { MmkvManager.decodeSettingsString(PREF_LON) }.getOrNull().orEmpty()
            MockGpsPoint.parse(lat, lon)?.let { startLoop(context.applicationContext, it) }
        }
    }

    fun syncWithExitIp(context: Context) {
        val app = context.applicationContext
        syncJob?.cancel()
        syncJob = scope.launch {
            _state.value = _state.value.copy(syncingExitIp = true, exitIpSyncFailed = false)
            val resolved = withContext(Dispatchers.IO) {
                runCatching { SpeedtestManager.getRemoteIPInfo() }.getOrNull()
            }
            val coords = resolveCoordinatesFromEndpoint(resolved)
            if (coords == null) {
                _state.value = _state.value.copy(
                    syncingExitIp = false,
                    exitIpSyncFailed = true,
                )
                return@launch
            }
            val (point, label) = coords
            runCatching {
                MmkvManager.encodeSettings(PREF_LAT, GpsLabProjection.input(point.latitude))
                MmkvManager.encodeSettings(PREF_LON, GpsLabProjection.input(point.longitude))
                MmkvManager.encodeSettings(PREF_LABEL, label)
            }
            _state.value = _state.value.copy(
                enabled = true,
                active = true,
                mode = MockGpsMode.EXIT_IP,
                point = point,
                label = label,
                syncingExitIp = false,
                exitIpSyncFailed = false,
                result = MockGpsSession.Result.Started,
            )
            startLoop(app, point)
        }
    }

    internal fun resolveCoordinatesFromEndpoint(info: SpeedtestManager.RemoteEndpointInfo?): Pair<MockGpsPoint, String>? {
        if (info == null) return null
        val lat = info.latitude
        val lon = info.longitude
        val point = if (lat != null && lon != null) {
            MockGpsPoint.create(lat, lon)
        } else {
            GpsLocationPresets.findByCountryCode(info.country)?.let { (cLat, cLon) ->
                MockGpsPoint.create(cLat, cLon)
            }
        } ?: return null
        val label = listOfNotNull(
            info.city?.takeIf { it.isNotBlank() },
            info.country?.takeIf { it.isNotBlank() },
        ).joinToString(", ")
        return point to label
    }

    fun stop(context: Context? = null, stopService: Boolean = true) {
        syncJob?.cancel()
        loopJob?.cancel()
        loopJob = null
        runCatching { MmkvManager.encodeSettings(PREF_ENABLED, false) }
        if (stopService) {
            context?.applicationContext?.let(MockGpsForegroundService::stop)
        }
        context?.applicationContext?.let(::removeTestProviders)
        _state.value = _state.value.copy(
            enabled = false,
            active = false,
            syncingExitIp = false,
            result = MockGpsSession.Result.Stopped,
        )
    }

    @Suppress("DEPRECATION")
    fun isMockAppSelected(context: Context): Boolean = try {
        val appOps = context.getSystemService(Context.APP_OPS_SERVICE) as? AppOpsManager
            ?: return false
        val mode = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            appOps.unsafeCheckOpNoThrow(AppOpsManager.OPSTR_MOCK_LOCATION, Process.myUid(), context.packageName)
        } else {
            appOps.checkOpNoThrow(AppOpsManager.OPSTR_MOCK_LOCATION, Process.myUid(), context.packageName)
        }
        mode == AppOpsManager.MODE_ALLOWED
    } catch (_: Throwable) {
        false
    }

    /**
     * Providers mocked for real location spoofing.
     * On API 31+ (Android 12+), Google Maps FusedLocationProviderClient consumes [LocationManager.FUSED_PROVIDER]
     * (`"fused"`) in addition to `gps` and `network`.
     */
    internal fun targetProviders(sdkInt: Int = Build.VERSION.SDK_INT): List<String> = buildList {
        add(LocationManager.GPS_PROVIDER)
        add(LocationManager.NETWORK_PROVIDER)
        if (sdkInt >= Build.VERSION_CODES.S) {
            add("fused")
        }
    }

    internal fun publishTickFromService(context: Context, point: MockGpsPoint): MockGpsSession.Result {
        val outcome = pushLocation(context, point)
        _state.value = _state.value.copy(
            active = outcome == MockGpsSession.Result.Started,
            enabled = outcome != MockGpsSession.Result.SelectApp && _state.value.enabled,
            result = outcome,
        )
        return outcome
    }

    private fun startLoop(app: Context, point: MockGpsPoint) {
        loopJob?.cancel()
        val serviceStarted = MockGpsForegroundService.start(app)
        if (serviceStarted) {
            // Immediate push for instant feedback; MockGpsForegroundService continues 1s ticks in foreground.
            loopJob = scope.launch {
                publishTickFromService(app, point)
            }
            return
        }
        loopJob = scope.launch {
            while (isActive && _state.value.enabled) {
                val activePoint = _state.value.point ?: point
                val outcome = pushLocation(app, activePoint)
                _state.value = _state.value.copy(
                    active = outcome == MockGpsSession.Result.Started,
                    result = outcome,
                )
                delay(1_000L)
            }
        }
    }

    @Suppress("DEPRECATION")
    private fun pushLocation(context: Context, point: MockGpsPoint): MockGpsSession.Result {
        if (!isMockAppSelected(context)) {
            testProviderInstalled = false
            return MockGpsSession.Result.SelectApp
        }
        val manager = context.getSystemService(LocationManager::class.java)
            ?: return MockGpsSession.Result.Unavailable
        val providers = targetProviders()
        return try {
            if (!testProviderInstalled) {
                installProvider(manager, providers.first())
                providers.drop(1).forEach { provider -> runCatching { installProvider(manager, provider) } }
                testProviderInstalled = true
            }
            publishToProvider(manager, providers.first(), point)
            providers.drop(1).forEach { provider -> runCatching { publishToProvider(manager, provider, point) } }
            MockGpsSession.Result.Started
        } catch (_: SecurityException) {
            testProviderInstalled = false
            // Keep WebView geolocation spoofing active even before Developer Options selection,
            // while clearly reporting SelectApp so the user can tap the guided Developer Options button.
            MockGpsSession.Result.SelectApp
        } catch (_: RuntimeException) {
            testProviderInstalled = false
            MockGpsSession.Result.Unavailable
        }
    }

    @Suppress("DEPRECATION")
    private fun installProvider(manager: LocationManager, provider: String) {
        runCatching { manager.removeTestProvider(provider) }
        val requiresSatellite = provider == LocationManager.GPS_PROVIDER
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            manager.addTestProvider(
                provider,
                ProviderProperties.Builder()
                    .setHasSatelliteRequirement(requiresSatellite)
                    .setPowerUsage(ProviderProperties.POWER_USAGE_LOW)
                    .setAccuracy(ProviderProperties.ACCURACY_FINE)
                    .build(),
            )
        } else {
            manager.addTestProvider(
                provider, false, requiresSatellite, false, false, false, false, false,
                ProviderProperties.POWER_USAGE_LOW, ProviderProperties.ACCURACY_FINE,
            )
        }
        manager.setTestProviderEnabled(provider, true)
    }

    private fun publishToProvider(manager: LocationManager, provider: String, point: MockGpsPoint) {
        manager.setTestProviderEnabled(provider, true)
        val location = Location(provider).apply {
            latitude = point.latitude
            longitude = point.longitude
            altitude = 42.0
            bearing = 0f
            speed = 0f
            accuracy = 5f
            time = System.currentTimeMillis()
            elapsedRealtimeNanos = SystemClock.elapsedRealtimeNanos()
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                verticalAccuracyMeters = 5f
                bearingAccuracyDegrees = 1f
                speedAccuracyMetersPerSecond = 0.5f
            }
        }
        manager.setTestProviderLocation(provider, location)
    }

    private fun removeTestProviders(context: Context) {
        val manager = context.getSystemService(LocationManager::class.java) ?: return
        targetProviders().forEach { provider ->
            runCatching { manager.removeTestProvider(provider) }
        }
        testProviderInstalled = false
    }
}
