package com.v2ray.ang.ui.main

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.test.*
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import org.junit.Rule
import org.junit.Test

class FoxAutomaticWarpCardTest {
    @get:Rule val compose = createComposeRule()

    @Test fun noToggleWithoutCapabilityAndOneAccessibleSwitchWhenAvailable() {
        val available = mutableStateOf(false)
        val enabled = mutableStateOf(false)
        val route = mutableStateOf(FoxEntryPresentation.Idle)
        compose.setContent {
            CompositionLocalProvider(
                LocalLayoutDirection provides LayoutDirection.Rtl,
                LocalDensity provides Density(LocalDensity.current.density, 1.7f),
            ) {
                Box(Modifier.width(320.dp)) {
                    MaterialTheme {
                        FoxAutomaticWarpCard(available.value, enabled.value, route.value, false) { enabled.value = it }
                    }
                }
            }
        }
        compose.onNodeWithTag("fox-auto-warp-toggle").assertDoesNotExist()
        compose.runOnIdle { available.value = true }
        compose.onNodeWithTag("fox-auto-warp-toggle").assertIsOff().performClick().assertIsOn()
        compose.onNodeWithTag("fox-auto-warp-status").assertDoesNotExist()
        compose.runOnIdle { route.value = FoxEntryPresentation.TryingWarp }
        compose.onNodeWithTag("fox-auto-warp-status").assertIsDisplayed()
    }
}
