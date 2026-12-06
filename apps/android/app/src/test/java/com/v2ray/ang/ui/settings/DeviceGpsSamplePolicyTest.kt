package com.v2ray.ang.ui.settings

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class DeviceGpsSamplePolicyTest {
    private fun sample(mock: Boolean = false, sample: Long = 11L, start: Long = 10L, now: Long = 12L,
                       latitude: Double = 35.0, longitude: Double = 51.0) =
        classifyDeviceGpsSample(mock, sample, start, now, latitude, longitude)

    @Test fun acceptsFreshFiniteCoordinates() {
        assertEquals(DeviceGpsSampleState.Available, sample())
    }

    @Test fun mockCanNeverBePresentedAsDeviceReading() {
        assertEquals(DeviceGpsSampleState.Mocked, sample(mock = true))
    }

    @Test fun rejectsCachedFutureAndInvalidFixes() {
        assertEquals(DeviceGpsSampleState.Invalid, sample(sample = 9))
        assertEquals(DeviceGpsSampleState.Invalid, sample(sample = 13))
        assertEquals(DeviceGpsSampleState.Invalid, sample(latitude = Double.NaN))
        assertEquals(DeviceGpsSampleState.Invalid, sample(longitude = -181.0))
    }

    @Test fun permissionResultCannotStartReadingUntilForeground() {
        val request = DeviceGpsPermissionRequest.InFlight
        fun resolve(started: Boolean = true, resumed: Boolean = false, blocked: Boolean = false, granted: Boolean = true) =
            request.resolved(started, resumed, blocked, granted)
        assertEquals(DeviceGpsPermissionResult.ReadOnResume, resolve())
        assertEquals(DeviceGpsPermissionResult.ReadNow, resolve(resumed = true))
        assertEquals(DeviceGpsPermissionResult.Denied, resolve(granted = false))
        assertEquals(DeviceGpsPermissionResult.Ignore, resolve(started = false))
        assertEquals(DeviceGpsPermissionResult.Ignore, resolve(blocked = true))
    }

    @Test fun abandoningPromptKeepsItsLateResultFromAuthorizingNewRead() {
        val abandoned = DeviceGpsPermissionRequest.InFlight.abandoned()
        assertEquals(DeviceGpsPermissionRequest.DiscardResult, abandoned)
        assertEquals(abandoned, abandoned.abandoned())
        assertEquals(DeviceGpsPermissionResult.Ignore, abandoned.resolved(started = true, resumed = true, blocked = false, granted = true))
        assertEquals(DeviceGpsPermissionRequest.Idle, DeviceGpsPermissionRequest.GrantedWhilePaused.abandoned())
    }
}
