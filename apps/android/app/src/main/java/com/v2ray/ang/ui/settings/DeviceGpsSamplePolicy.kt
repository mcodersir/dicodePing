package com.v2ray.ang.ui.settings

/** Small, pure trust check. Coordinates never leave the GPS lab. */
internal enum class DeviceGpsSampleState { Available, Mocked, Invalid }

internal fun classifyDeviceGpsSample(
    mock: Boolean,
    elapsedNanos: Long,
    requestedNanos: Long,
    observedNanos: Long,
    latitude: Double,
    longitude: Double,
): DeviceGpsSampleState = when {
    mock -> DeviceGpsSampleState.Mocked
    requestedNanos <= 0L || elapsedNanos < requestedNanos || elapsedNanos > observedNanos ||
        !latitude.isFinite() || latitude !in -90.0..90.0 ||
        !longitude.isFinite() || longitude !in -180.0..180.0 -> DeviceGpsSampleState.Invalid
    else -> DeviceGpsSampleState.Available
}
