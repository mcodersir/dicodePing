package com.v2ray.ang.ui.settings

import android.Manifest
import androidx.activity.compose.LocalActivityResultRegistryOwner
import androidx.activity.result.ActivityResultRegistry
import androidx.activity.result.ActivityResultRegistryOwner
import androidx.activity.result.contract.ActivityResultContract
import androidx.core.app.ActivityOptionsCompat
import androidx.compose.foundation.layout.Column
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import kotlinx.coroutines.awaitCancellation
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test

class LocalDeviceGpsCardTest {
    @get:Rule val compose = createComposeRule()
    private val context get() = InstrumentationRegistry.getInstrumentation().targetContext
    private fun text(id: Int) = compose.onNodeWithText(context.getString(id))

    @Test
    fun permissionRequestedOnlyOnTapAndDenialDoesNotRead() {
        val permission = LocalPermissionRegistry()
        var reads = 0
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(LocalActivityResultRegistryOwner provides permission) {
                    Column {
                        LocalDeviceGpsCard(blockedByMock = false, hasPrecisePermission = { false }) {
                            reads++
                            DeviceGpsReading.Unavailable
                        }
                    }
                }
            }
        }
        text(R.string.gps_lab_device_privacy).assertIsDisplayed()
        text(R.string.gps_lab_device_read).assertIsEnabled()
        text(R.string.gps_lab_device_permission).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(0, reads)
            assertEquals(emptyList<List<String>>(), permission.launches)
        }
        text(R.string.gps_lab_device_read).performClick().assertIsNotEnabled()
        compose.runOnIdle {
            assertEquals(listOf(listOf(Manifest.permission.ACCESS_FINE_LOCATION, Manifest.permission.ACCESS_COARSE_LOCATION)),
                permission.launches)
            assertEquals(0, reads)
            permission.deliverDenied()
        }
        text(R.string.gps_lab_device_permission).assertIsDisplayed()
        text(R.string.gps_lab_device_read).assertIsEnabled()
        compose.runOnIdle { assertEquals(0, reads) }
    }

    @Test
    fun mockActivationCancelsReadAndCannotLaunchPermission() {
        val permission = LocalPermissionRegistry()
        val mock = mutableStateOf(false)
        var reads = 0
        var cancellations = 0
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(LocalActivityResultRegistryOwner provides permission) {
                    Column {
                        LocalDeviceGpsCard(mock.value, hasPrecisePermission = { true }) {
                            reads++
                            try { awaitCancellation() } finally { cancellations++ }
                        }
                    }
                }
            }
        }
        compose.runOnIdle { assertEquals(0, reads) }
        text(R.string.gps_lab_device_read).performClick()
        text(R.string.gps_lab_device_reading).assertIsDisplayed()
        compose.runOnIdle { mock.value = true }
        text(R.string.gps_lab_device_blocked).assertIsDisplayed()
        text(R.string.gps_lab_device_read).assertDoesNotExist()
        text(R.string.gps_lab_device_reading).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(1, reads)
            assertEquals(1, cancellations)
            assertEquals(0, permission.launches.size)
        }
    }

    @Test
    fun lifecycleStopAndCloseCancelWithoutAutomaticallyRestarting() {
        val permission = LocalPermissionRegistry()
        val lifecycle = LabLifecycle()
        val visible = mutableStateOf(true)
        var reads = 0
        var cancellations = 0
        InstrumentationRegistry.getInstrumentation().runOnMainSync {
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalActivityResultRegistryOwner provides permission,
                    LocalLifecycleOwner provides lifecycle,
                ) {
                    if (visible.value) Column {
                        LocalDeviceGpsCard(blockedByMock = false, hasPrecisePermission = { true }) {
                            reads++
                            try { awaitCancellation() } finally { cancellations++ }
                        }
                    }
                }
            }
        }
        text(R.string.gps_lab_device_read).performClick()
        text(R.string.gps_lab_device_reading).assertIsDisplayed()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.CREATED }
        text(R.string.gps_lab_device_reading).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(1, reads)
            assertEquals(1, cancellations)
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        text(R.string.gps_lab_device_read).assertIsEnabled()
        compose.runOnIdle { assertEquals(1, reads) }
        text(R.string.gps_lab_device_read).performClick()
        text(R.string.gps_lab_device_reading).assertIsDisplayed()
        compose.runOnIdle { visible.value = false }
        text(R.string.gps_lab_device_heading).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(2, reads)
            assertEquals(2, cancellations)
            assertEquals(0, permission.launches.size)
        }
    }

    @Test
    fun previouslyDisplayedSyntheticCoordinatesAreClearedOnStop() {
        val permission = LocalPermissionRegistry()
        val lifecycle = LabLifecycle()
        var reads = 0
        InstrumentationRegistry.getInstrumentation().runOnMainSync {
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalActivityResultRegistryOwner provides permission,
                    LocalLifecycleOwner provides lifecycle,
                ) {
                    Column {
                        LocalDeviceGpsCard(blockedByMock = false, hasPrecisePermission = { true }) {
                            reads++
                            DeviceGpsReading.Fresh(0.0, 0.0)
                        }
                    }
                }
            }
        }
        val point = "\u2066${GpsLabProjection.input(0.0)}, ${GpsLabProjection.input(0.0)}\u2069"
        val shown = compose.onNodeWithText(context.getString(R.string.gps_lab_device_result, point))
        shown.assertDoesNotExist()
        text(R.string.gps_lab_device_read).performClick()
        shown.assertIsDisplayed()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.CREATED }
        shown.assertDoesNotExist()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.RESUMED }
        shown.assertDoesNotExist()
        compose.runOnIdle { assertEquals(1, reads) }
    }

    @Test
    fun pauseHidesCoordinatesAndCancelsInFlightReadBeforeStop() {
        val permission = LocalPermissionRegistry()
        val lifecycle = LabLifecycle()
        var reads = 0
        var cancellations = 0
        InstrumentationRegistry.getInstrumentation().runOnMainSync {
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalActivityResultRegistryOwner provides permission,
                    LocalLifecycleOwner provides lifecycle,
                ) {
                    Column {
                        LocalDeviceGpsCard(blockedByMock = false, hasPrecisePermission = { true }) {
                            reads++
                            if (reads == 1) DeviceGpsReading.Fresh(0.0, 0.0)
                            else try { awaitCancellation() } finally { cancellations++ }
                        }
                    }
                }
            }
        }
        val point = "\u2066${GpsLabProjection.input(0.0)}, ${GpsLabProjection.input(0.0)}\u2069"
        val shown = compose.onNodeWithText(context.getString(R.string.gps_lab_device_result, point))
        text(R.string.gps_lab_device_read).performClick()
        shown.assertIsDisplayed()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.STARTED }
        shown.assertDoesNotExist()
        text(R.string.gps_lab_device_read).performClick()
        compose.runOnIdle {
            assertEquals(1, reads)
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        shown.assertDoesNotExist()
        text(R.string.gps_lab_device_read).performClick()
        text(R.string.gps_lab_device_reading).assertIsDisplayed()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.STARTED }
        text(R.string.gps_lab_device_reading).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(2, reads)
            assertEquals(1, cancellations)
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        text(R.string.gps_lab_device_read).assertIsEnabled()
        compose.runOnIdle { assertEquals(2, reads) }
    }

    @Test
    fun permissionGrantedWhilePausedWaitsForResumeButStopDiscardsIt() {
        val permission = LocalPermissionRegistry()
        val lifecycle = LabLifecycle()
        var granted = false
        var reads = 0
        InstrumentationRegistry.getInstrumentation().runOnMainSync {
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        compose.setContent {
            MaterialTheme {
                CompositionLocalProvider(
                    LocalActivityResultRegistryOwner provides permission,
                    LocalLifecycleOwner provides lifecycle,
                ) {
                    Column {
                        LocalDeviceGpsCard(blockedByMock = false, hasPrecisePermission = { granted }) {
                            reads++
                            DeviceGpsReading.Unavailable
                        }
                    }
                }
            }
        }
        text(R.string.gps_lab_device_read).performClick().assertIsNotEnabled()
        compose.runOnIdle {
            lifecycle.registry.currentState = Lifecycle.State.STARTED
            granted = true
            permission.deliver(granted = true)
            assertEquals(0, reads)
        }
        text(R.string.gps_lab_device_read).assertIsNotEnabled()
        compose.runOnIdle { lifecycle.registry.currentState = Lifecycle.State.RESUMED }
        text(R.string.gps_lab_device_unavailable).assertIsDisplayed()
        compose.runOnIdle {
            assertEquals(1, reads)
            granted = false
        }
        text(R.string.gps_lab_device_read).performClick().assertIsNotEnabled()
        compose.runOnIdle {
            lifecycle.registry.currentState = Lifecycle.State.CREATED
            lifecycle.registry.currentState = Lifecycle.State.RESUMED
        }
        // Keep the abandoned prompt's result separate from later taps.
        text(R.string.gps_lab_device_read).assertIsNotEnabled()
        compose.runOnIdle {
            granted = true
            permission.deliver(granted = true)
        }
        text(R.string.gps_lab_device_read).assertIsEnabled()
        text(R.string.gps_lab_device_unavailable).assertDoesNotExist()
        compose.runOnIdle {
            assertEquals(2, permission.launches.size)
            assertEquals(1, reads)
        }
    }

    private class LabLifecycle : LifecycleOwner {
        val registry = LifecycleRegistry(this)
        override val lifecycle: Lifecycle get() = registry
    }

    private class LocalPermissionRegistry : ActivityResultRegistry(), ActivityResultRegistryOwner {
        override val activityResultRegistry: ActivityResultRegistry get() = this
        val launches = mutableListOf<List<String>>()
        private var pendingRequestCode: Int? = null

        override fun <I, O> onLaunch(
            requestCode: Int,
            contract: ActivityResultContract<I, O>,
            input: I,
            options: ActivityOptionsCompat?,
        ) {
            val permissions = (input as Array<*>).map { it as String }
            launches += permissions
            pendingRequestCode = requestCode
        }

        fun deliverDenied() = deliver(granted = false)

        fun deliver(granted: Boolean) {
            val code = checkNotNull(pendingRequestCode)
            pendingRequestCode = null
            check(dispatchResult(code, launches.last().associateWith { granted }))
        }
    }
}
