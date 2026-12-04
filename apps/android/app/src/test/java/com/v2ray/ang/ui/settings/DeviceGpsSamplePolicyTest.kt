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
}
