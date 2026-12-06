package com.v2ray.ang.core

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import android.os.SystemClock
import androidx.core.content.ContextCompat
import androidx.test.core.app.ActivityScenario
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.helper.MessageHelper
import com.v2ray.ang.service.AppliedVpnSplitTunnel
import com.v2ray.ang.service.VpnSplitMode
import com.v2ray.ang.ui.perappproxy.PerAppProxyActivity
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.net.InetAddress
import java.net.ServerSocket
import java.net.SocketTimeoutException
import java.util.UUID
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

/** Actual Android VPN UID assignment and private daemon receipts; intentionally no packet probe. */
class SplitTunnelOwnedVpn514Test {
    private data class OsVpn(val netId: Int, val singleUid: Int?)
    private data class Event(val key: Int, val requestId: String?, val content: String?)

    @Suppress("DEPRECATION")
    @Test fun allowlistAppliesToItsExactVpnAndLeavesNoReceiptAfterStopOrFailedReplacement() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        assumeTrue("Requires explicit opt-in on a disposable, offline API 36 emulator",
            InstrumentationRegistry.getArguments().getString("dicodeOwnedSplitVpnApi36") == "true")
        assertEquals(36, Build.VERSION.SDK_INT)
        val context = instrumentation.targetContext
        val ownerUid = context.applicationInfo.uid
        val connectivity = context.getSystemService(ConnectivityManager::class.java)
        fun shellRead(command: String): String =
            ParcelFileDescriptor.AutoCloseInputStream(instrumentation.uiAutomation.executeShellCommand(command))
                .bufferedReader().use { it.readText().trim() }
        assertTrue("This test must never run on a physical or shared device",
            shellRead("getprop ro.kernel.qemu") == "1" || shellRead("getprop ro.boot.qemu") == "1")
        fun requireOfflineCarrier() {
            assertFalse("Prepare the disposable emulator with no connected internet carrier; this test will not change radios or policy",
                connectivity.allNetworks.any { network ->
                    connectivity.getNetworkCapabilities(network)?.let { caps ->
                        caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) &&
                            !caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
                    } == true
                })
        }
        fun osVpn(): OsVpn? {
            // 'networks' only dumps recorded state. The ConnectivityService '--diag' option
            // performs measurements and must not be used by this test.
            val dump = shellRead("dumpsys -t 3 connectivity networks")
            check("Permission Denial" !in dump && "Can't find service" !in dump && "DUMP TIMEOUT" !in dump) {
                "Android did not return VPN network state"
            }
            return ownedVpn(dump, ownerUid)
        }
        requireOfflineCarrier()
        assertNull("Stop any earlier fixture VPN before running this test", osVpn())
        assertNull("The disposable emulator harness must already hold VPN consent; this test does not grant it",
            VpnService.prepare(context))
        val shellPackage = "com.android.shell"
        val shellUid = context.packageManager.getPackageUid(shellPackage, 0)
        assertNotEquals("The selected fixture and service must have different UIDs", shellUid, ownerUid)
        val absentPackage = "org.dicodeping.fixture.unavailable514"
        assertThrows(android.content.pm.PackageManager.NameNotFoundException::class.java) {
            context.packageManager.getPackageUid(absentPackage, 0)
        }

        val preferences = MMKV.mmkvWithID("SETTING", MMKV.MULTI_PROCESS_MODE)
        val boolKeys = mapOf(
            AppConfig.PREF_PER_APP_PROXY to true,
            AppConfig.PREF_BYPASS_APPS to false,
            AppConfig.PREF_ROOT_MODE_ENABLE to false,
            AppConfig.PREF_USE_HEV_TUNNEL to true,
            AppConfig.PREF_PROXY_SHARING to false,
            AppConfig.PREF_IPV6_ENABLED to false,
        )
        val stringKeys = mapOf(
            AppConfig.PREF_MODE to AppConfig.VPN,
            AppConfig.PREF_VPN_BYPASS_LAN to "2",
            AppConfig.PREF_DELAY_TEST_URL to "http://127.0.0.1:9",
        )
        val oldBooleans = boolKeys.keys.associateWith { key ->
            if (preferences.containsKey(key)) preferences.decodeBool(key) else null
        }
        val oldStrings = stringKeys.keys.associateWith { preferences.decodeString(it) }
        val oldPackages = preferences.decodeStringSet(AppConfig.PREF_PER_APP_PROXY_SET)?.toSet()
        val previousRecord = preferences.decodeString(ModulePreferenceRecord.KEY)
        val oldSelected = MmkvManager.getSelectServer()

        val events = LinkedBlockingQueue<Event>()
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context?, intent: Intent?) {
                val key = intent?.getIntExtra("key", 0) ?: return
                events.offer(Event(key, intent.getStringExtra(MessageHelper.EXTRA_REQUEST_ID),
                    intent.getStringExtra("content")))
            }
        }
        fun awaitEvent(timeoutMs: Long, accept: (Event) -> Boolean): Event? {
            val end = SystemClock.elapsedRealtime() + timeoutMs
            while (true) {
                val remaining = end - SystemClock.elapsedRealtime()
                if (remaining <= 0) return null
                val event = events.poll(remaining, TimeUnit.MILLISECONDS) ?: return null
                if (accept(event)) return event
            }
        }
        fun requestStatus(timeoutMs: Long): AndroidModuleStatus514.Snapshot? {
            val nonce = UUID.randomUUID().toString()
            MessageHelper.sendMsg2Service(context, AppConfig.MSG_MODULE_RUNTIME_REQUEST, nonce)
            val reply = awaitEvent(timeoutMs) {
                it.key == AppConfig.MSG_MODULE_RUNTIME_RESPONSE && it.requestId == nonce
            } ?: return null
            return checkNotNull(AndroidModuleStatus514.decode(reply.content.orEmpty())) {
                "The daemon reply did not contain a valid bounded module-status receipt"
            }
        }
        fun startOwned(guid: String, apps: Set<String>): String {
            requireOfflineCarrier()
            assertTrue(preferences.encode(AppConfig.PREF_PER_APP_PROXY_SET, apps))
            events.clear()
            return LauncherManager.beginConnectionRequest().also { request ->
                LauncherManager.startService(context, guid, request)
            }
        }
        fun verifyReady(request: String, expectedUnavailable: Int): OsVpn {
            val ready = awaitEvent(25_000) {
                it.key == AppConfig.MSG_STATE_START_SUCCESS || it.key == AppConfig.MSG_STATE_START_FAILURE
            }
            assertNotNull("The production VPN did not finish starting", ready)
            assertEquals("The production VPN did not reach ready state", AppConfig.MSG_STATE_START_SUCCESS, ready?.key)
            assertEquals("The ready event must be for the fixture's exact launch", request, ready?.content)
            assertTrue(LauncherManager.isConnectionRequestCurrent(request))
            val network = checkNotNull(osVpn()) { "Android did not register the owned VPN interface" }
            assertTrue("Android's VPN UID assignment must contain only the selected shell UID",
                network.singleUid == shellUid && network.singleUid != ownerUid)
            assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.AllowSelected, 1, expectedUnavailable),
                requestStatus(5_000)?.splitTunnel)
            assertEquals("The same Android interface must still own the receipt after the nonce round trip",
                network, osVpn())
            requireOfflineCarrier()
            return network
        }
        fun waitUntilVpnGone() {
            val end = SystemClock.elapsedRealtime() + 8_000
            while (SystemClock.elapsedRealtime() < end && osVpn() != null) Thread.sleep(100)
            assertNull("An owned Android VPN interface survived cleanup", osVpn())
        }
        fun requireNoSplitReceipt() {
            assertNull("An old VPN still reported a positive receipt", requestStatus(1_200)?.splitTunnel)
        }

        var createdGuid: String? = null
        var foreground: ActivityScenario<PerAppProxyActivity>? = null
        ContextCompat.registerReceiver(context, receiver, IntentFilter(AppConfig.BROADCAST_ACTION_ACTIVITY),
            ContextCompat.RECEIVER_NOT_EXPORTED)
        try {
            val manualRecord = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Udp443 to true)))
            assertTrue(preferences.encode(ModulePreferenceRecord.KEY, manualRecord.encode()))
            boolKeys.forEach { (key, value) -> assertTrue(preferences.encode(key, value)) }
            stringKeys.forEach { (key, value) -> assertTrue(preferences.encode(key, value)) }
            // The real launcher starts a foreground service. Keep the existing local-only
            // app picker resumed, like a normal visible caller, without toggling any setting.
            foreground = ActivityScenario.launch(PerAppProxyActivity::class.java)
            // Only a reserved IPv4 loopback endpoint. No HTTP, DNS, shell networking or packet probes.
            ServerSocket(0, 4, InetAddress.getByName("127.0.0.1")).use { upstream ->
                val guid = MmkvManager.encodeServerConfig("", ProfileItem(configType = EConfigType.SOCKS,
                    remarks = "Owned split VPN fixture", server = "127.0.0.1", serverPort = upstream.localPort.toString()))
                assertTrue(guid.isNotEmpty())
                createdGuid = guid
                val firstRequest = startOwned(guid, setOf(shellPackage))
                val firstNetwork = verifyReady(firstRequest, expectedUnavailable = 0)

                LauncherManager.stopService(context)
                assertNotNull("The first VPN did not acknowledge stop",
                    awaitEvent(15_000) { it.key == AppConfig.MSG_STATE_STOP_SUCCESS })
                waitUntilVpnGone()
                requireNoSplitReceipt()

                val replacementRequest = startOwned(guid, setOf(shellPackage, absentPackage))
                assertNotEquals(firstRequest, replacementRequest)
                val replacement = verifyReady(replacementRequest, expectedUnavailable = 1)
                assertNotEquals("The replacement must be a new Android VPN network", firstNetwork.netId, replacement.netId)

                LauncherManager.stopService(context)
                assertNotNull("The replacement VPN did not acknowledge stop",
                    awaitEvent(15_000) { it.key == AppConfig.MSG_STATE_STOP_SUCCESS })
                waitUntilVpnGone()
                requireNoSplitReceipt()

                val invalidRequest = startOwned(guid, setOf(absentPackage))
                assertNotEquals(replacementRequest, invalidRequest)
                val rejected = awaitEvent(15_000) {
                    it.key == AppConfig.MSG_STATE_START_SUCCESS || it.key == AppConfig.MSG_STATE_START_FAILURE
                }
                assertEquals("An unavailable-only allowlist must not establish an unrestricted VPN",
                    AppConfig.MSG_STATE_START_FAILURE, rejected?.key)
                waitUntilVpnGone()
                requireNoSplitReceipt()
                requireOfflineCarrier()
                upstream.soTimeout = 150
                assertThrows("The no-traffic fixture must not open even an upstream loopback session",
                    SocketTimeoutException::class.java) { upstream.accept().close() }
            }
        } finally {
            LauncherManager.stopService(context)
            try {
                waitUntilVpnGone()
            } finally {
                context.unregisterReceiver(receiver)
                createdGuid?.let(MmkvManager::tryRemoveServer)
                MmkvManager.setSelectServer(oldSelected.orEmpty())
                oldBooleans.forEach { (key, value) ->
                    if (value == null) preferences.removeValueForKey(key) else preferences.encode(key, value)
                }
                oldStrings.forEach { (key, value) ->
                    if (value == null) preferences.removeValueForKey(key) else preferences.encode(key, value)
                }
                if (oldPackages == null) preferences.removeValueForKey(AppConfig.PREF_PER_APP_PROXY_SET)
                else preferences.encode(AppConfig.PREF_PER_APP_PROXY_SET, oldPackages)
                if (previousRecord == null) preferences.removeValueForKey(ModulePreferenceRecord.KEY)
                else preferences.encode(ModulePreferenceRecord.KEY, previousRecord)
                foreground?.close()
            }
        }
    }

    /** Android 16 AOSP prints 'Uid:' only for a single UID; a range or absent scope isn't proof. */
    private fun ownedVpn(dump: String, uid: Int): OsVpn? {
        val owner = Regex("""(?:^|\s)OwnerUid: (\d+)(?=\s|]|$)""")
        val transports = Regex("""Transports: ([A-Z0-9_|]+)""")
        val netId = Regex("""^NetworkAgentInfo\{network\{(\d+)\}""")
        val single = Regex("""(?:^|\s)Uid: (\d+)(?=\s|]|$)""")
        val rows = dump.lineSequence().map(String::trimStart).filter { row ->
            row.startsWith("NetworkAgentInfo{") && owner.find(row)?.groupValues?.get(1)?.toIntOrNull() == uid &&
                transports.find(row)?.groupValues?.get(1)?.split('|')?.contains("VPN") == true
        }.toList()
        if (rows.isEmpty()) return null
        val row = rows.single()
        return OsVpn(checkNotNull(netId.find(row)?.groupValues?.get(1)?.toIntOrNull()) {
            "Unexpected Android network identifier format in the disposable fixture"
        }, single.find(row)?.groupValues?.get(1)?.toIntOrNull())
    }
}
