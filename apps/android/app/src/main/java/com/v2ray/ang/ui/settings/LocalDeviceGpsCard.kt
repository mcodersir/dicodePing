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
                cleanup = { runCatching { manager.removeUpdates(listener) }; Unit }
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
    var job by remember { mutableStateOf<Job?>(null) }
    var waitingForPermission by remember { mutableStateOf(false) }
    var reading by remember { mutableStateOf<DeviceGpsReading>(DeviceGpsReading.Idle) }
    fun clear() {
        job?.cancel()
        job = null
        waitingForPermission = false
        reading = DeviceGpsReading.Idle
    }
    fun requestReading() {
        if (blockedByMock || !owner.lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED) ||
            reading == DeviceGpsReading.Reading) return
        reading = DeviceGpsReading.Reading
        job = scope.launch { reading = readFix() }
    }
    DisposableEffect(owner) {
        val observer = LifecycleEventObserver { _, event -> if (event == Lifecycle.Event.ON_STOP) clear() }
        owner.lifecycle.addObserver(observer)
        onDispose {
            owner.lifecycle.removeObserver(observer)
            job?.cancel()
        }
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
        if (waitingForPermission) {
            waitingForPermission = false
            if (owner.lifecycle.currentState.isAtLeast(Lifecycle.State.STARTED) && !blockedByMock) {
                if (hasPrecisePermission()) requestReading()
                else reading = DeviceGpsReading.Permission
            }
        }
    }
    LaunchedEffect(blockedByMock) { if (blockedByMock) clear() }

    Text(stringResource(R.string.gps_lab_device_heading), style = MaterialTheme.typography.titleSmall)
    Text(stringResource(R.string.gps_lab_device_privacy), style = MaterialTheme.typography.bodySmall)
    if (blockedByMock) {
        Text(stringResource(R.string.gps_lab_device_blocked))
        return
    }
    OutlinedButton(
        enabled = !waitingForPermission && reading != DeviceGpsReading.Reading,
        onClick = {
            if (hasPrecisePermission()) {
                requestReading()
            } else {
                waitingForPermission = true
                permission.launch(arrayOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION))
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
