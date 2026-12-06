package com.v2ray.ang.ui.modules

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.assertTextContains
import androidx.compose.ui.test.hasTestTag
import androidx.compose.ui.test.isEnabled
import androidx.compose.ui.test.junit4.v2.createEmptyComposeRule
import androidx.compose.ui.test.onAllNodesWithTag
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performScrollTo
import androidx.core.content.ContextCompat
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidManagedModules
import com.v2ray.ang.core.AndroidSmartRoutePolicy
import com.v2ray.ang.core.AndroidSmartRuntime514
import com.v2ray.ang.core.AutomaticConnectionCheck
import com.v2ray.ang.core.ConnectionAdBlock
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.core.ModuleDomainExceptions514
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.helper.MessageHelper
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** Owned emulator only: actual proxy daemon and Compose UI, neither sends an upstream probe. */
class ModuleRuntimeStatus514IntegrationTest {
    @get:Rule val compose = createEmptyComposeRule()

    @Test fun activeModuleReportedByDaemonAndClearedOnStop() {
        val ctx = InstrumentationRegistry.getInstrumentation().targetContext
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val oldMode = MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)
        val oldRoot = if (settings.containsKey(AppConfig.PREF_ROOT_MODE_ENABLE)) settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE) else null
        val oldSharing = if (settings.containsKey(AppConfig.PREF_PROXY_SHARING))
            settings.decodeBool(AppConfig.PREF_PROXY_SHARING) else null
        val oldPort = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_PORT)
        val oldSelected = MmkvManager.getSelectServer()
        val oldUser = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_USERNAME)
        val oldPassword = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_PASSWORD)
        val oldSmart = checkNotNull(MmkvManager.withSmartRoutePreferences { _, store -> store.read() })
        val exceptionsFile = File(ctx.noBackupFilesDir, "connection-module-domain-exceptions-v1")
        val previousExceptions = exceptionsFile.takeIf(File::isFile)?.readBytes()
        val events = LinkedBlockingQueue<Int>()
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context?, intent: Intent?) {
                events.offer(intent?.getIntExtra("key", 0) ?: 0)
            }
        }
        fun awaitEvent(expected: Int) {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(20)
            while (System.nanoTime() < deadline) {
                val event = events.poll(250, TimeUnit.MILLISECONDS)
                if (event == expected) return
                check(event != AppConfig.MSG_STATE_START_FAILURE) { "Fixture daemon failed to start" }
            }
            error("Expected daemon lifecycle notification not received")
        }
        ContextCompat.registerReceiver(ctx, receiver, IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY),
            ContextCompat.RECEIVER_NOT_EXPORTED)
        var guid: String? = null
        try {
            settings.removeValueForKey(ModulePreferenceRecord.KEY)
            val snapshot = checkNotNull(MmkvManager.readModulePreferences(300))
            val filters = checkNotNull(MmkvManager.updateModulePreferences(
                mapOf(AndroidManagedModules.Module.Ads to false, AndroidManagedModules.Module.Trackers to true,
                    AndroidManagedModules.Module.PostConnectCheck to false),
                snapshot,
            ))
            if (exceptionsFile.exists()) assertTrue(exceptionsFile.delete())
            val exceptEveryTracker = ConnectionAdBlock.trackerFamilies.indices.fold(ModuleDomainExceptions514.Families.Empty) {
                mask, index -> mask.toggled(ConnectionAdBlock.adFamilies.size + index)
            }
            checkNotNull(MmkvManager.updateModuleDomainExceptions(
                ModuleDomainExceptions514.Revision.Empty, exceptEveryTracker, filters,
            ) { true })
            // The exact Settings option. Keep the fixture local-only and make the optional
            // unauthenticated diagnostic structurally ineligible, regardless of preset.
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, "Proxy only")
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_USERNAME, "owned-fixture-user")
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PASSWORD, "owned-fixture-password")
            MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false)
            MmkvManager.encodeSettings(AppConfig.PREF_PROXY_SHARING, false)
            val port = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { it.localPort }
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PORT, port.toString())
            // The upstream merely occupies a loopback port. The test makes no data-path connection.
            ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { upstream ->
                val key = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
                    remarks = "Module status fixture", server = "127.0.0.1", serverPort = upstream.localPort.toString()))
                guid = key
                MmkvManager.setSelectServer(key)
                ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                    val tag = "module-runtime-ad_block"
                    compose.onNodeWithTag(tag).assertDoesNotExist()
                    val priorRequest = LauncherManager.connectionRequestVersion()
                    val prior = assertSmartReady(ctx)
                    assertEquals(AndroidManagedModules.Mode.ProxyOnly, prior.binding.route.mode)
                    assertEquals(false, prior.binding.route.diagnosticAvailable)
                    assertEquals(false, AndroidSmartRoutePolicy.savedValues(prior.version, prior.binding).ads)

                    clickSmart("smart-profile-Security")
                    clickSmart("smart-apply")
                    compose.onNodeWithTag("smart-confirm").performClick()
                    compose.waitUntil(7_500) {
                        compose.onAllNodesWithTag("smart-remove").fetchSemanticsNodes().isNotEmpty()
                    }
                    val confirmed = assertSmartReady(ctx)
                    assertEquals(true, confirmed.version.choice?.values?.ads)
                    assertEquals(false, confirmed.version.choice?.values?.postConnectCheck)
                    assertEquals(filters, MmkvManager.readModulePreferences(300))
                    // Saving a preset neither creates a live receipt nor asks the launcher to connect.
                    assertEquals(priorRequest, LauncherManager.connectionRequestVersion())
                    compose.onNodeWithTag(tag).assertDoesNotExist()
                    var diagnosticUnavailable = ""
                    scenario.onActivity { diagnosticUnavailable = it.getString(R.string.smart_apply_diagnostic_unavailable) }
                    compose.onNodeWithTag("smart-exclusion-PostConnectCheck").performScrollTo().assertIsDisplayed()
                        .assertTextContains(diagnosticUnavailable)
                    var activeLabel = ""
                    var optOutLabel = ""
                    var omittedLabel = ""
                    scenario.onActivity {
                        activeLabel = it.getString(R.string.module_runtime_active)
                        optOutLabel = it.getString(R.string.module_runtime_disabled)
                        omittedLabel = it.getString(R.string.module_runtime_domain_rule_not_included)
                        LauncherManager.startService(it, key)
                    }
                    awaitEvent(AppConfig.MSG_STATE_START_SUCCESS)
                    compose.waitUntil(7_500) { compose.onAllNodesWithTag(tag).fetchSemanticsNodes().isNotEmpty() }
                    compose.onNodeWithTag(tag).performScrollTo().assertIsDisplayed()
                        .assertTextContains(activeLabel, substring = true)
                    compose.onNodeWithTag("module-runtime-anti_tracking").assertTextContains(omittedLabel, substring = true)
                    compose.onNodeWithTag("module-runtime-connection_route_check")
                        .assertTextContains(optOutLabel, substring = true)
                    compose.onNodeWithTag("module-runtime-recent-check-0").assertDoesNotExist()

                    // Model a transition in the UI while the owned old daemon can still answer.
                    // Neither the previous active row nor a history refresh may restore it.
                    MessageHelper.sendMsg2UI(ctx, AppConfig.MSG_STATE_CONNECTING, "")
                    MessageHelper.sendMsg2UI(ctx, AppConfig.MSG_MODULE_RUNTIME_CHANGED, "")
                    awaitEvent(AppConfig.MSG_MODULE_RUNTIME_CHANGED)
                    compose.waitUntil(5_000) { compose.onAllNodesWithTag(tag).fetchSemanticsNodes().isEmpty() }
                    compose.waitForIdle()
                    compose.onNodeWithTag(tag).assertDoesNotExist()

                    // Only a new running notification allows a fresh authoritative read.
                    MessageHelper.sendMsg2UI(ctx, AppConfig.MSG_STATE_RUNNING, "")
                    compose.waitUntil(7_500) { compose.onAllNodesWithTag(tag).fetchSemanticsNodes().isNotEmpty() }
                    compose.onNodeWithTag(tag).assertTextContains(activeLabel, substring = true)

                    // A failed launch likewise must not present the old successful state.
                    MessageHelper.sendMsg2UI(ctx, AppConfig.MSG_STATE_START_FAILURE, "")
                    awaitEvent(AppConfig.MSG_STATE_START_FAILURE)
                    compose.waitUntil(5_000) { compose.onAllNodesWithTag(tag).fetchSemanticsNodes().isEmpty() }

                    LauncherManager.stopService(ctx)
                    awaitEvent(AppConfig.MSG_STATE_STOP_SUCCESS)
                    compose.waitUntil(5_000) { compose.onAllNodesWithTag(tag).fetchSemanticsNodes().isEmpty() }
                }
            }
        } finally {
            LauncherManager.stopService(ctx)
            ctx.unregisterReceiver(receiver)
            if (previousExceptions == null) exceptionsFile.delete() else exceptionsFile.writeBytes(previousExceptions)
            guid?.takeIf { it.isNotBlank() }?.let(MmkvManager::removeServer)
            oldSelected?.let(MmkvManager::setSelectServer)
            MmkvManager.withSmartRoutePreferences { _, store ->
                val latest = checkNotNull(store.read())
                if (latest.choice != oldSmart.choice) {
                    checkNotNull(store.replace(latest, oldSmart.choice) { true })
                }
            }
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_USERNAME, oldUser)
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PASSWORD, oldPassword)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, oldMode)
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PORT, oldPort)
            if (oldRoot == null) settings.removeValueForKey(AppConfig.PREF_ROOT_MODE_ENABLE)
            else MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, oldRoot)
            if (oldSharing == null) settings.removeValueForKey(AppConfig.PREF_PROXY_SHARING)
            else MmkvManager.encodeSettings(AppConfig.PREF_PROXY_SHARING, oldSharing)
            if (oldRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, oldRecord)
        }
    }

    @Test fun boundedCheckHistoryAppearsAndClearsWithoutInterruptingActiveModules() {
        val ctx = InstrumentationRegistry.getInstrumentation().targetContext
        val settings = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val oldRecord = settings.decodeString(ModulePreferenceRecord.KEY)
        val oldMode = MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)
        val oldRoot = if (settings.containsKey(AppConfig.PREF_ROOT_MODE_ENABLE)) settings.decodeBool(AppConfig.PREF_ROOT_MODE_ENABLE) else null
        val oldSharing = if (settings.containsKey(AppConfig.PREF_PROXY_SHARING))
            settings.decodeBool(AppConfig.PREF_PROXY_SHARING) else null
        val oldPort = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_PORT)
        val oldSelected = MmkvManager.getSelectServer()
        val oldUser = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_USERNAME)
        val oldPassword = MmkvManager.decodeSettingsString(AppConfig.PREF_SOCKS_PASSWORD)
        val oldDelayUrl = MmkvManager.decodeSettingsString(AppConfig.PREF_DELAY_TEST_URL)
        val events = LinkedBlockingQueue<Pair<Int, String?>>()
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context?, intent: Intent?) {
                events.offer((intent?.getIntExtra("key", 0) ?: 0) to intent?.getStringExtra(MessageHelper.EXTRA_REQUEST_ID))
            }
        }
        fun awaitEvent(expected: Int): String? {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(20)
            while (System.nanoTime() < deadline) {
                val event = events.poll(250, TimeUnit.MILLISECONDS) ?: continue
                if (event.first == expected) return event.second
                check(event.first != AppConfig.MSG_STATE_START_FAILURE) { "Fixture daemon failed to start" }
            }
            error("Expected daemon lifecycle notification $expected not received")
        }
        ContextCompat.registerReceiver(ctx, receiver, IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY),
            ContextCompat.RECEIVER_NOT_EXPORTED)
        var guid: String? = null
        val upstream = ServerSocket(0, 4, InetAddress.getByName("127.0.0.1"))
        val server = thread(isDaemon = true) {
            while (!upstream.isClosed) {
                val client = runCatching { upstream.accept() }.getOrNull() ?: break
                thread(isDaemon = true) {
                    client.use { socket ->
                        socket.soTimeout = 4_000
                        val input = socket.getInputStream()
                        val output = socket.getOutputStream()
                        val ver = input.read()
                        val nMethods = input.read()
                        if (ver != 5 || nMethods < 0) return@use
                        repeat(nMethods) { input.read() }
                        output.write(byteArrayOf(5, 0))
                        output.flush()
                        val head = ByteArray(4)
                        if (input.read(head) != 4 || head[1].toInt() != 1) return@use
                        when (head[3].toInt()) {
                            1 -> { val addr = ByteArray(4); input.read(addr) }
                            3 -> { val len = input.read(); if (len > 0) input.read(ByteArray(len)) }
                            4 -> input.read(ByteArray(16))
                        }
                        input.read(); input.read()
                        output.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
                        output.flush()
                        val reader = input.bufferedReader()
                        while (true) {
                            val line = reader.readLine() ?: break
                            if (line.isEmpty()) break
                        }
                        output.write("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray())
                        output.flush()
                    }
                }
            }
        }
        try {
            settings.removeValueForKey(ModulePreferenceRecord.KEY)
            val snapshot = checkNotNull(MmkvManager.readModulePreferences(300))
            checkNotNull(MmkvManager.updateModulePreferences(
                mapOf(AndroidManagedModules.Module.Ads to true, AndroidManagedModules.Module.PostConnectCheck to true),
                snapshot,
            ))
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, "Proxy only")
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_USERNAME, "")
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PASSWORD, "")
            MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, false)
            MmkvManager.encodeSettings(AppConfig.PREF_PROXY_SHARING, false)
            MmkvManager.encodeSettings(AppConfig.PREF_DELAY_TEST_URL, "http://owned.invalid/generate_204")
            val port = ServerSocket(0, 1, InetAddress.getByName("127.0.0.1")).use { it.localPort }
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PORT, port.toString())
            val key = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
                remarks = "Check history fixture", server = "127.0.0.1", serverPort = upstream.localPort.toString()))
            guid = key
            MmkvManager.setSelectServer(key)
            ActivityScenario.launch(ModulesActivity::class.java).use { scenario ->
                val requestVersion = LauncherManager.beginConnectionRequest()
                var activeLabel = ""
                var cancelLabel = ""
                scenario.onActivity {
                    activeLabel = it.getString(R.string.module_runtime_active)
                    cancelLabel = it.getString(R.string.action_cancel)
                    LauncherManager.startService(it, key, requestVersion)
                }
                val generation = checkNotNull(awaitEvent(AppConfig.MSG_STATE_START_SUCCESS))
                MessageHelper.sendMsg2Service(ctx, AppConfig.MSG_MEASURE_DELAY,
                    AutomaticConnectionCheck.requestId(requestVersion, generation))
                compose.waitUntil(10_000) {
                    compose.onAllNodesWithTag("module-runtime-recent-check-0").fetchSemanticsNodes().isNotEmpty()
                }
                compose.onNodeWithTag("module-runtime-ad_block").performScrollTo()
                    .assertTextContains(activeLabel, substring = true)
                compose.onNodeWithTag("module-runtime-history-clear").performScrollTo().assertIsDisplayed().performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("module-runtime-history-confirm").fetchSemanticsNodes().isNotEmpty()
                }
                compose.onNodeWithText(cancelLabel).performClick()
                compose.onNodeWithTag("module-runtime-recent-check-0").assertExists()

                compose.onNodeWithTag("module-runtime-history-clear").performScrollTo().performClick()
                compose.waitUntil(5_000) {
                    compose.onAllNodesWithTag("module-runtime-history-confirm").fetchSemanticsNodes().isNotEmpty()
                }
                compose.onNodeWithTag("module-runtime-history-confirm").performClick()
                compose.waitUntil(7_500) {
                    compose.onAllNodesWithTag("module-runtime-recent-check-0").fetchSemanticsNodes().isEmpty() &&
                        compose.onAllNodesWithTag("module-runtime-history-clear").fetchSemanticsNodes().isEmpty()
                }
                compose.onNodeWithTag("module-runtime-ad_block").performScrollTo()
                    .assertTextContains(activeLabel, substring = true)
                assertEquals(requestVersion, LauncherManager.connectionRequestVersion())

                LauncherManager.stopService(ctx)
                awaitEvent(AppConfig.MSG_STATE_STOP_SUCCESS)
            }
        } finally {
            runCatching { upstream.close() }
            server.join(2_000)
            LauncherManager.stopService(ctx)
            ctx.unregisterReceiver(receiver)
            guid?.takeIf { it.isNotBlank() }?.let(MmkvManager::removeServer)
            oldSelected?.let(MmkvManager::setSelectServer)
            MmkvManager.encodeSettings(AppConfig.PREF_DELAY_TEST_URL, oldDelayUrl)
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_USERNAME, oldUser)
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PASSWORD, oldPassword)
            MmkvManager.encodeSettings(AppConfig.PREF_MODE, oldMode)
            MmkvManager.encodeSettings(AppConfig.PREF_SOCKS_PORT, oldPort)
            if (oldRoot == null) settings.removeValueForKey(AppConfig.PREF_ROOT_MODE_ENABLE)
            else MmkvManager.encodeSettings(AppConfig.PREF_ROOT_MODE_ENABLE, oldRoot)
            if (oldSharing == null) settings.removeValueForKey(AppConfig.PREF_PROXY_SHARING)
            else MmkvManager.encodeSettings(AppConfig.PREF_PROXY_SHARING, oldSharing)
            if (oldRecord == null) settings.removeValueForKey(ModulePreferenceRecord.KEY)
            else settings.encode(ModulePreferenceRecord.KEY, oldRecord)
        }
    }

    private fun assertSmartReady(context: Context): AndroidSmartRuntime514.State.Ready {
        val state = AndroidSmartRuntime514.read(context)
        return checkNotNull(state as? AndroidSmartRuntime514.State.Ready) {
            "Proxy-only Smart fixture is ineligible: $state"
        }
    }

    private fun clickSmart(tag: String) {
        try {
            compose.waitUntil(7_500) {
                compose.onAllNodes(hasTestTag(tag) and isEnabled()).fetchSemanticsNodes().size == 1
            }
            compose.onNodeWithTag(tag).performScrollTo().assertIsDisplayed().performClick()
        } catch (failure: AssertionError) {
            throw AssertionError("Proxy-only Smart fixture could not click $tag: " +
                failure.message?.lineSequence()?.firstOrNull()).apply { initCause(failure) }
        }
    }

}
