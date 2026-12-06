package com.v2ray.ang.ui.settings

import android.Manifest
import android.annotation.SuppressLint
import android.content.Context
import android.content.pm.PackageManager
import android.location.Location
import android.location.LocationListener
import android.location.LocationManager
import android.os.Bundle
import android.os.Looper
import android.os.SystemClock
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.core.content.ContextCompat
import androidx.core.location.LocationCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.v2ray.ang.R
import kotlin.coroutines.resume
import kotlinx.coroutines.Job
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull

internal sealed interface DeviceGpsReading {
    data object Idle : DeviceGpsReading
    data object Reading : DeviceGpsReading
    data object Permission : DeviceGpsReading
    data object Unavailable : DeviceGpsReading
    data object TimedOut : DeviceGpsReading
    data object Mocked : DeviceGpsReading
    data class Fresh(val latitude: Double, val longitude: Double) : DeviceGpsReading {
        override fun toString() = "Fresh([private])"
    }
}

private fun hasPrecisePermission(context: Context) =
    ContextCompat.checkSelfPermission(context, Manifest.permission.ACCESS_FINE_LOCATION) ==
        PackageManager.PERMISSION_GRANTED

@SuppressLint("MissingPermission") // Permission is checked immediately before requesting updates.
private suspend fun readSingleGpsFix(context: Context): DeviceGpsReading {
    val manager = context.getSystemService(LocationManager::class.java) ?: return DeviceGpsReading.Unavailable
    val provider = LocationManager.GPS_PROVIDER
    if (!hasPrecisePermission(context)) return DeviceGpsReading.Permission
    var cleanup: (() -> Unit)? = null
    return try {
        if (!manager.isProviderEnabled(provider)) return DeviceGpsReading.Unavailable
        val requestedAt = SystemClock.elapsedRealtimeNanos()
        withTimeoutOrNull(12_000L) {
            suspendCancellableCoroutine { continuation ->
                val listener = object : LocationListener {
                    override fun onLocationChanged(location: Location) {
                        if (!continuation.isActive || location.provider != LocationManager.GPS_PROVIDER) return
                        val result = classifyDeviceGpsSample(
                            LocationCompat.isMock(location), location.elapsedRealtimeNanos,
                            requestedAt, SystemClock.elapsedRealtimeNanos(), location.latitude, location.longitude,
                        )
                        when (result) {
                            DeviceGpsSampleState.Available -> continuation.resume(DeviceGpsReading.Fresh(location.latitude, location.longitude))
                            DeviceGpsSampleState.Mocked -> continuation.resume(DeviceGpsReading.Mocked)
                            DeviceGpsSampleState.Invalid -> Unit // Ignore cached/invalid readings, until timeout.
                        }
                    }

                    override fun onProviderDisabled(provider: String) {
                        if (continuation.isActive) continuation.resume(DeviceGpsReading.Unavailable)
                    }
                    override fun onProviderEnabled(provider: String) = Unit
                    @Suppress("OVERRIDE_DEPRECATION")
                    override fun onStatusChanged(provider: String?, status: Int, extras: Bundle?) = Unit
                }
                // The enclosing finally runs after success, timeout and all other cancellation.
                cleanup = { runCatching { manager.removeUpdates(listener) } }
                try {
                    manager.requestLocationUpdates(provider, 0L, 0f, listener, Looper.getMainLooper())
                } catch (_: SecurityException) {
                    if (continuation.isActive) continuation.resume(DeviceGpsReading.Permission)
                } catch (_: IllegalArgumentException) {
                    if (continuation.isActive) continuation.resume(DeviceGpsReading.Unavailable)
                }
            }
        } ?: DeviceGpsReading.TimedOut
    } catch (_: SecurityException) {
        DeviceGpsReading.Permission
    } catch (_: IllegalArgumentException) {
        DeviceGpsReading.Unavailable
    } finally {
        cleanup?.invoke()
    }
}

@Composable
internal fun LocalDeviceGpsCard(blockedByMock: Boolean) {
    val context = LocalContext.current.applicationContext
    LocalDeviceGpsCard(
        blockedByMock = blockedByMock,
        hasPrecisePermission = { hasPrecisePermission(context) },
        readFix = { readSingleGpsFix(context) },
    )
}

// Keep the real Activity Result permission contract; only the permission check and fix supplier
// may be substituted by local instrumentation fixtures.
@Composable
internal fun LocalDeviceGpsCard(
    blockedByMock: Boolean,
    hasPrecisePermission: () -> Boolean,
    readFix: suspend () -> DeviceGpsReading,
) {
    val owner = LocalLifecycleOwner.current
    val scope = rememberCoroutineScope()
    val isMockBlocked by rememberUpdatedState(blockedByMock)
    val checkPermission by rememberUpdatedState(hasPrecisePermission)
    val obtainFix by rememberUpdatedState(readFix)
    var job by remember { mutableStateOf<Job?>(null) }
    var permissionRequest by remember { mutableStateOf(DeviceGpsPermissionRequest.Idle) }
    var reading by remember { mutableStateOf<DeviceGpsReading>(DeviceGpsReading.Idle) }
    fun isInteractive() = !isMockBlocked && owner.lifecycle.currentState == Lifecycle.State.RESUMED
    fun clearReading() {
        job?.cancel()
        job = null
        reading = DeviceGpsReading.Idle
    }
    fun discardPermissionRequest() {
        // Keep a discarded dialog in flight until it returns, so its result cannot
        // accidentally satisfy a different tap after stop or mock activation.
        permissionRequest = permissionRequest.abandoned()
    }
    fun requestReading() {
        if (!isInteractive() || reading == DeviceGpsReading.Reading) return
        if (!checkPermission()) {
            reading = DeviceGpsReading.Permission
            return
        }
        reading = DeviceGpsReading.Reading
        job = scope.launch {
            val result = obtainFix()
            ensureActive()
            if (isInteractive()) reading = result
        }
    }
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event ->
            when (event) {
                Lifecycle.Event.ON_PAUSE -> clearReading()
                Lifecycle.Event.ON_STOP -> {
                    clearReading()
                    discardPermissionRequest()
                }
                Lifecycle.Event.ON_RESUME -> {
                    if (permissionRequest == DeviceGpsPermissionRequest.GrantedWhilePaused) {
                        permissionRequest = DeviceGpsPermissionRequest.Idle
                        requestReading()
                    }
                }
                else -> Unit
            }
        }
        owner.lifecycle.addObserver(observer)
        onDispose {
            owner.lifecycle.removeObserver(observer)
            clearReading()
            discardPermissionRequest()
        }
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { result ->
        val state = owner.lifecycle.currentState
        val resolution = permissionRequest.resolved(
            started = state.isAtLeast(Lifecycle.State.STARTED),
            resumed = state == Lifecycle.State.RESUMED,
            blocked = isMockBlocked,
            granted = result[Manifest.permission.ACCESS_FINE_LOCATION] == true && checkPermission(),
        )
        permissionRequest = DeviceGpsPermissionRequest.Idle
        when (resolution) {
            DeviceGpsPermissionResult.Denied -> reading = DeviceGpsReading.Permission
            DeviceGpsPermissionResult.ReadNow -> requestReading()
            DeviceGpsPermissionResult.ReadOnResume -> permissionRequest = DeviceGpsPermissionRequest.GrantedWhilePaused
            DeviceGpsPermissionResult.Ignore -> Unit
        }
    }
    LaunchedEffect(blockedByMock) {
        if (blockedByMock) {
            clearReading()
            discardPermissionRequest()
        }
    }

    Text(stringResource(R.string.gps_lab_device_heading), style = MaterialTheme.typography.titleSmall)
    Text(stringResource(R.string.gps_lab_device_privacy), style = MaterialTheme.typography.bodySmall)
    if (blockedByMock) {
        Text(stringResource(R.string.gps_lab_device_blocked))
        return
    }
    OutlinedButton(
        enabled = permissionRequest == DeviceGpsPermissionRequest.Idle && reading != DeviceGpsReading.Reading,
        onClick = {
            if (isInteractive() && permissionRequest == DeviceGpsPermissionRequest.Idle) {
                if (checkPermission()) requestReading()
                else {
                    permissionRequest = DeviceGpsPermissionRequest.InFlight
                    permission.launch(arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION))
                }
            }
        },
    ) { Text(stringResource(R.string.gps_lab_device_read)) }
    val result = reading
    if (result is DeviceGpsReading.Fresh) {
        val coordinates = "\u2066${GpsLabProjection.input(result.latitude)}, ${GpsLabProjection.input(result.longitude)}\u2069"
        Text(stringResource(R.string.gps_lab_device_result, coordinates))
    } else {
        val message = when (result) {
            DeviceGpsReading.Reading -> R.string.gps_lab_device_reading
            DeviceGpsReading.Permission -> R.string.gps_lab_device_permission
            DeviceGpsReading.Unavailable -> R.string.gps_lab_device_unavailable
            DeviceGpsReading.TimedOut -> R.string.gps_lab_device_timeout
            DeviceGpsReading.Mocked -> R.string.gps_lab_device_mocked
            else -> null
        }
        if (message != null) Text(stringResource(message))
    }
}
