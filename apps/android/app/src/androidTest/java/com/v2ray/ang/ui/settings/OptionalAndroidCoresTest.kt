package com.v2ray.ang.ui.settings

import android.app.DownloadManager
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.mutableStateOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertIsEnabled
import androidx.compose.ui.test.assertIsNotEnabled
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import androidx.test.platform.app.InstrumentationRegistry
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import java.io.File
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Rule
import org.junit.Test

class OptionalAndroidCoresTest {
    @get:Rule val compose = createComposeRule()

    private val context get() = InstrumentationRegistry.getInstrumentation().targetContext

    @Test
    fun cancelOnlyRemovesPendingDownloadAndKeepsInstalledCore() {
        val root = File(context.cacheDir, "optional-core-ui-fixture-${System.nanoTime()}").apply { mkdirs() }
        val onDiskCore = File(root, "fixture-core").apply { writeBytes(byteArrayOf(1, 7, 42)) }
        val staged = File(root, "pending.apk").apply { writeBytes(byteArrayOf(2, 3)) }
        val transfer = mutableStateOf(OptionalCoreTransfer(id = 91, status = DownloadManager.STATUS_RUNNING, fraction = 0.4f))
        val calls = mutableListOf<Long>()
        try {
            compose.setContent {
                MaterialTheme {
                    CompositionLocalProvider(
                        LocalGlassAppearance provides true,
                        LocalLayoutDirection provides LayoutDirection.Rtl,
                    ) {
                        Box(Modifier.width(320.dp)) {
                            OptionalCoreDownloadCard(
                                singBoxInstalled = onDiskCore.isFile,
                                aetherInstalled = false,
                                transfer = transfer.value,
                                onPrimaryAction = { error("Disabled action invoked") },
                                onCancel = {
                                    cancelOptionalDownload(transfer.value.id, {
                                        calls += it
                                        if (staged.delete()) 1 else 0
                                    }) { transfer.value = OptionalCoreTransfer(canceled = true) }
                                },
                            )
                        }
                    }
                }
            }
            val installed = context.getString(R.string.dicode_optional_core_installed, "sing-box")
            compose.onNodeWithText(installed).assertIsDisplayed()
            compose.onNodeWithText(context.getString(R.string.dicode_optional_progress, 40)).assertIsDisplayed()
            compose.onNodeWithText(context.getString(R.string.optional_cores_downloading)).assertIsNotEnabled()
            val cancel = context.getString(R.string.dicode_optional_cancel)
            compose.onNodeWithText(cancel).assertIsDisplayed().performClick()
            compose.onNodeWithText(cancel).assertDoesNotExist()
            compose.onNodeWithText(context.getString(R.string.dicode_optional_canceled)).assertIsDisplayed()
            compose.onNodeWithText(context.getString(R.string.dicode_optional_download_full)).assertIsEnabled()
            compose.onNodeWithText(installed).assertIsDisplayed()
            compose.runOnIdle {
                assertEquals(listOf(91L), calls)
                assertEquals(false, staged.exists())
                assertArrayEquals(byteArrayOf(1, 7, 42), onDiskCore.readBytes())
            }
        } finally {
            root.deleteRecursively()
        }
    }

    @Test
    fun verificationFailureHidesInstallerAndAllowsRetry() {
        val transfer = mutableStateOf(OptionalCoreTransfer(id = 91, status = DownloadManager.STATUS_SUCCESSFUL))
        var verifiedAttempts = 0
        var retries = 0
        compose.setContent {
            MaterialTheme {
                OptionalCoreDownloadCard(
                    singBoxInstalled = false,
                    aetherInstalled = false,
                    transfer = transfer.value,
                    onPrimaryAction = {
                        if (transfer.value.ready) {
                            verifiedAttempts++
                            transfer.value = transfer.value.copy(rejected = true)
                        } else {
                            retries++
                        }
                    },
                    onCancel = { error("No active transfer") },
                )
            }
        }
        val installer = context.getString(R.string.dicode_optional_open_installer)
        compose.onNodeWithText(installer).assertIsDisplayed().performClick()
        compose.onNodeWithText(installer).assertDoesNotExist()
        compose.onNodeWithText(context.getString(R.string.dicode_optional_rejected)).assertIsDisplayed()
        compose.onNodeWithText(context.getString(R.string.dicode_optional_retry)).assertIsDisplayed().performClick()
        compose.runOnIdle {
            assertEquals(1, verifiedAttempts)
            assertEquals(1, retries)
        }
    }
}
