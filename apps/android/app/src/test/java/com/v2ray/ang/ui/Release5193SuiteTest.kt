package com.v2ray.ang.ui

import android.util.Log
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AetherCoreManager
import com.v2ray.ang.core.AetherIdentityManager
import com.v2ray.ang.core.CoreConfigManager
import com.v2ray.ang.core.FoxTelecomTransport
import com.v2ray.ang.dto.V2rayConfig
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.AetherTransport
import com.v2ray.ang.handler.AngConfigManager
import com.v2ray.ang.handler.TrafficStatsManager
import com.v2ray.ang.service.NetworkMonitor
import com.v2ray.ang.ui.main.WHATS_NEW_VERSION
import com.v2ray.ang.ui.main.whatsNewSections
import com.v2ray.ang.ui.settings.OptionalCoreSplitCatalogReader
import com.v2ray.ang.util.HttpUtil
import com.v2ray.ang.util.LogUtil
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.time.LocalDate

class Release5193SuiteTest {

    @Test
    fun usqueAndAetherRegisterSupplySslCertDirAndForwardFlags(@TempDir tempDir: File) {
        val workDir = File(tempDir, "work").apply { mkdirs() }
        val cacheDir = File(tempDir, "cache").apply { mkdirs() }
        val env = AetherCoreManager.goTlsEnvironment(workDir, cacheDir)
        assertTrue(env[AetherCoreManager.CERT_DIR_ENV]?.contains("/apex/com.android.conscrypt/cacerts") == true)
        assertTrue(env[AetherCoreManager.CERT_DIR_ENV]?.contains("/system/etc/security/cacerts") == true)
        assertEquals(workDir.absolutePath, env["HOME"])
        assertEquals(cacheDir.absolutePath, env["TMPDIR"])

        // Validate usque-config.json checking
        val usqueConfig = File(workDir, "usque-config.json")
        assertFalse(AetherCoreManager.isValidUsqueConfig(usqueConfig))
        usqueConfig.writeText("")
        assertFalse(AetherCoreManager.isValidUsqueConfig(usqueConfig))
        usqueConfig.writeText("{invalid")
        assertFalse(AetherCoreManager.isValidUsqueConfig(usqueConfig))
        usqueConfig.writeText("""{"id":"abc"}""")
        assertTrue(AetherCoreManager.isValidUsqueConfig(usqueConfig))

        // Build Usque args with valid config (skips spawning binary) and verify forwarded flags + auto SNI expansion
        val usqueArgs = AetherCoreManager.buildUsqueProcessArguments(
            executable = File("/tmp/libusque.so"),
            keysDir = workDir,
            arguments = listOf(
                "--bind", "127.0.0.1:10819",
                "--masque-sni", "auto",
                "--h2",
                "--ip", "both",
                "--upstream", "socks5://127.0.0.1:10820",
            ),
            cacheDir = cacheDir,
        )
        assertTrue("--http2" in usqueArgs)
        assertTrue("--dual" in usqueArgs)
        assertEquals("socks5://127.0.0.1:10820", usqueArgs[usqueArgs.indexOf("--upstream") + 1])
        AppConfig.AETHER_MASQUE_SNI_FALLBACKS.forEach { candidate ->
            assertTrue(candidate in usqueArgs, "Expected auto SNI candidate $candidate in $usqueArgs")
        }
        assertFalse("auto" in usqueArgs)

        // Missing Aether identity .toml triggers --register <which> --config <path>
        val registerCmd = AetherCoreManager.buildAetherRegisterArguments(
            executable = File("/tmp/libaether.so"),
            workDir = workDir,
            keysDir = workDir,
            arguments = listOf("--protocol", "masque", "--upstream", "socks5://127.0.0.1:10820"),
        )
        assertNotNull(registerCmd)
        assertEquals("masque", registerCmd!![registerCmd.indexOf("--register") + 1])
        assertEquals(File(workDir, AetherIdentityManager.BASE_FILE).absolutePath, registerCmd[registerCmd.indexOf("--config") + 1])
        assertEquals("socks5://127.0.0.1:10820", registerCmd[registerCmd.indexOf("--upstream") + 1])

        // Once identity .toml exists and is valid, pre-registration is skipped
        File(workDir, AetherIdentityManager.MASQUE_FILE).writeText("device_id = \"dev-1\"\nipv4 = \"172.16.0.2\"\n")
        assertNull(
            AetherCoreManager.buildAetherRegisterArguments(
                executable = File("/tmp/libaether.so"),
                workDir = workDir,
                keysDir = workDir,
                arguments = listOf("--protocol", "masque"),
            )
        )
    }

    @Test
    fun commaAndBackslashInProxyChainRemarksRoundTripCleanly() {
        val members = listOf("US, Dallas", "EU\\North, 1", "Tokyo Fast")
        val encoded = ProfileItem.proxyChainProfilesOf(members)
        val decoded = ProfileItem.proxyChainMembersOf(encoded)
        assertEquals(members, decoded)
    }

    @Test
    fun httpUtilAndAngConfigManagerGuardMalformedUrlsWithoutCrashing() {
        val malformed = listOf("", "not a url", "http://[bad-ipv6", "://missing-scheme", "https://exa mple.com")
        malformed.forEach { input ->
            assertEquals(input, HttpUtil.toIdnUrl(input))
            assertNull(AngConfigManager.parseSafeUri(input))
        }
        assertEquals("https://xn--fsqu00a.xn--fiqs8s/path", HttpUtil.toIdnUrl("https://例子.中国/path"))
        assertEquals("https://example.com/sub#MySub", AngConfigManager.parseSafeUri("https://example.com/sub#MySub")?.toString())
    }

    @Test
    fun networkMonitorIgnoresUnchangedCallbacksAndDebouncesTransientLost() {
        val tracker = NetworkMonitor.UpstreamTracker<String>()

        // Initial network available dispatches underlying, no handover
        val first = tracker.onAvailable("cell-1", validated = true, transportsMask = 1)
        assertTrue(first.dispatchUnderlying)
        assertFalse(first.triggerHandover)

        // Identical capabilities callback is ignored (PattNG #66)
        assertFalse(tracker.onCapabilitiesChanged("cell-1", validated = true, transportsMask = 1))

        // Capability validation change dispatches once, then duplicates ignored
        assertTrue(tracker.onCapabilitiesChanged("cell-1", validated = false, transportsMask = 1))
        assertFalse(tracker.onCapabilitiesChanged("cell-1", validated = false, transportsMask = 1))

        // Transient onLost -> same network returns before grace expiry: no handover, no underlying flap
        assertTrue(tracker.onLost("cell-1"))
        val blipBack = tracker.onAvailable("cell-1", validated = false, transportsMask = 1)
        assertFalse(blipBack.dispatchUnderlying)
        assertFalse(blipBack.triggerHandover)
        // Late grace expiration is a no-op since upstream returned
        assertFalse(tracker.onLostGraceExpired("cell-1"))

        // Genuinely different network triggers handover
        val wifi = tracker.onAvailable("wifi-2", validated = true, transportsMask = 2)
        assertTrue(wifi.dispatchUnderlying)
        assertTrue(wifi.triggerHandover)
    }

    @Test
    fun logUtilNoneDisablesAllLogLevelsIncludingDiagnosticGate() {
        try {
            LogUtil.setLogLevelForTesting("none")
            assertFalse(LogUtil.isEnabled(Log.VERBOSE))
            assertFalse(LogUtil.isEnabled(Log.DEBUG))
            assertFalse(LogUtil.isEnabled(Log.INFO))
            assertFalse(LogUtil.isEnabled(Log.WARN))
            assertFalse(LogUtil.isEnabled(Log.ERROR))

            LogUtil.setLogLevelForTesting("error")
            assertFalse(LogUtil.isEnabled(Log.INFO))
            assertTrue(LogUtil.isEnabled(Log.ERROR))
        } finally {
            LogUtil.resetLogLevelForTesting()
        }
    }

    @Test
    fun speedtestTrimStripsIncompatibleDialModeAndDanglingDialerProxy() {
        val hop = V2rayConfig.OutboundBean(tag = "hop-1", protocol = "vless")
        val dangling = V2rayConfig.OutboundBean(
            tag = "proxy",
            protocol = "vless",
            streamSettings = V2rayConfig.OutboundBean.StreamSettingsBean(
                sockopt = V2rayConfig.OutboundBean.StreamSettingsBean.SockoptBean(
                    dialMode = "code-1",
                    dialerProxy = "missing-fragment-tag",
                ),
            ),
        )
        val validChain = V2rayConfig.OutboundBean(
            tag = "chain",
            protocol = "socks",
            streamSettings = V2rayConfig.OutboundBean.StreamSettingsBean(
                sockopt = V2rayConfig.OutboundBean.StreamSettingsBean.SockoptBean(
                    dialMode = "ForceIP",
                    dialerProxy = "hop-1",
                ),
            ),
        )
        val config = V2rayConfig(
            log = V2rayConfig.LogBean(),
            inbounds = arrayListOf(),
            outbounds = arrayListOf(hop, dangling, validChain),
            routing = V2rayConfig.RoutingBean(domainStrategy = "IPIfNonMatch", rules = arrayListOf()),
        )

        CoreConfigManager.trimLiteSpeedtestConfig(config)
        assertNull(dangling.streamSettings?.sockopt?.dialMode)
        assertNull(dangling.streamSettings?.sockopt?.dialerProxy)
        assertNull(validChain.streamSettings?.sockopt?.dialMode)
        assertEquals("hop-1", validChain.streamSettings?.sockopt?.dialerProxy)
    }

    @Test
    fun trafficStatsPruneThrottlingScannerDownsamplingAnd5193Presets() {
        try {
            TrafficStatsManager.resetPruneThrottleForTesting()
            val today = LocalDate.of(2026, 12, 14)
            assertTrue(TrafficStatsManager.shouldPrune(today, 1_000L))
            TrafficStatsManager.markPrunedForTesting(today, 1_000L)
            assertFalse(TrafficStatsManager.shouldPrune(today, 2_000L))
            assertTrue(TrafficStatsManager.shouldPrune(today, 1_000L + TrafficStatsManager.PRUNE_INTERVAL_MS))
            assertTrue(TrafficStatsManager.shouldPrune(today.plusDays(1), 2_000L))
        } finally {
            TrafficStatsManager.resetPruneThrottleForTesting()
        }

        assertEquals(1, ScannerActivity.calculateSampleSize(800, 600, 1024))
        assertEquals(4, ScannerActivity.calculateSampleSize(4096, 3072, 1024))

        val caps = FoxTelecomTransport.Capabilities(usque = true, aether = false, fox = true, psiphon = true, ownedWarp = false)
        assertEquals(AetherTransport.HTTP2, FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.STRICT_IRAN_MASQUE, caps).transport)
        assertEquals(false, FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.BARE_WARP, caps).chainFox)
        assertTrue(FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.TLS_FRAGMENT_SNI, caps).fragment)
        assertEquals(true, FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.PROTON_WARP_CHAIN, caps).chainFox)

        assertEquals("5.1.95", WHATS_NEW_VERSION)
        assertEquals(2, whatsNewSections.size)
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("5.1.95", "5.1.95-android9"))
    }
}
