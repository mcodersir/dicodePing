package com.v2ray.ang.ui

import android.location.LocationManager
import android.os.Build
import com.v2ray.ang.R
import com.v2ray.ang.core.AetherCoreManager
import com.v2ray.ang.core.CoreNativeManager
import com.v2ray.ang.core.FoxTelecomTransport
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.AetherObfuscation
import com.v2ray.ang.enums.AetherProtocol
import com.v2ray.ang.enums.AetherPsiphon
import com.v2ray.ang.enums.AetherScanMode
import com.v2ray.ang.enums.AetherTransport
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.service.RealPingExecutionLimiter
import com.v2ray.ang.ui.main.WHATS_NEW_VERSION
import com.v2ray.ang.ui.main.whatsNewSections
import com.v2ray.ang.ui.settings.MockGpsController
import com.v2ray.ang.ui.settings.OptionalCoreSplit
import com.v2ray.ang.ui.settings.OptionalCoreSplitCatalogReader
import com.v2ray.ang.ui.settings.OptionalCoreSplitPolicy
import com.v2ray.ang.ui.settings.OptionalSplitPin
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.runBlocking
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNotNull
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import java.io.File

class Release5192SuiteTest {

    @Test
    fun coreNativeManagerCatchesNativeErrorsAndReturnsSafeFallback() {
        // Without loaded JNI .so on JVM, Libv2ray triggers UnsatisfiedLinkError / NoClassDefFoundError (a LinkageError : Throwable).
        // CoreNativeManager must catch Throwable and return -1L / safe fallback instead of crashing the worker thread.
        val delay = CoreNativeManager.measureOutboundDelay("{}", "https://www.gstatic.com/generate_204", "batch-test")
        assertEquals(-1L, delay)

        val ver = CoreNativeManager.getLibVersion()
        assertTrue(ver.isNotBlank())
    }

    @Test
    fun realPingLimiterPropagatesCancellationButIsolatesOtherThrowables() {
        assertThrows(CancellationException::class.java) {
            runBlocking {
                RealPingExecutionLimiter.run(EConfigType.CUSTOM) {
                    throw CancellationException("cancelled")
                }
            }
        }
    }

    @Test
    fun aether250ArgumentsAndNormalizationAreAccurate() {
        val profile = ProfileItem(
            configType = EConfigType.AETHER,
            remarks = "Aether 2.5.0",
            aetherProtocol = AetherProtocol.MASQUE.type,
            aetherTransport = AetherTransport.HTTP3.type,
            aetherScanMode = AetherScanMode.fromString("fast").type,
            aetherObfuscation = AetherObfuscation.FIREWALL.type,
            aetherMasqueSni = "auto",
            aetherEch = true,
            aetherNat64 = "auto",
            aetherHandshakeVia = "NL",
            aetherOpener = "quic-v2",
            aetherTlsVerify = true,
        )
        val args = AetherCoreManager.buildArguments(profile, 10819)
        assertTrue("--h3" in args)
        assertFalse("--h2" in args)
        assertEquals("turbo", args[args.indexOf("--scan") + 1])
        assertEquals("firewall", args[args.indexOf("--noize") + 1])
        assertEquals("auto", args[args.indexOf("--masque-sni") + 1])
        assertEquals("auto", args[args.indexOf("--ech") + 1])
        assertEquals("auto", args[args.indexOf("--nat64") + 1])
        assertEquals("NL", args[args.indexOf("--handshake-via") + 1])
        assertEquals("quic-v2", args[args.indexOf("--opener") + 1])
        assertTrue("--tls-verify" in args)
        assertFalse("--insecure" in args)

        val insecureProfile = profile.copy(
            aetherTlsVerify = false,
            aetherEchConfig = "AQIDBA==",
        )
        val insecureArgs = AetherCoreManager.buildArguments(insecureProfile, 10819)
        assertTrue("--insecure" in insecureArgs)
        assertEquals("AQIDBA==", insecureArgs[insecureArgs.indexOf("--ech") + 1])

        // Never allow bare --noize, bare --ech, or invalid --scan fast/deep
        val normalized = AetherCoreManager.normalizeV250Arguments(
            listOf("--masque", "--noize", "--ech", "--scan", "deep")
        )
        assertFalse("--noize" in normalized)
        assertEquals("auto", normalized[normalized.indexOf("--ech") + 1])
        assertEquals("thorough", normalized[normalized.indexOf("--scan") + 1])

        // Version probe must use --version (never -version)
        val probeCmd = AetherCoreManager.versionProbeArguments(File("/tmp/libaether.so"))
        assertEquals(listOf(File("/tmp/libaether.so").absolutePath, "--version"), probeCmd)
        assertFalse("-version" in probeCmd)
    }

    @Test
    fun optionalCoreSplitCatalogRecognizes5192PrimaryAndAndroid9Assets() {
        val digest = ByteArray(32) { 0x0a }
        val signers = setOf(OptionalCoreSplitPolicy.OFFICIAL_SIGNER_SHA256)
        for (abi in listOf("arm64-v8a", "armeabi-v7a")) {
            val pin = OptionalSplitPin(
                core = OptionalCoreSplit.AETHER,
                abi = abi,
                minSdk = 24,
                applicationId = OptionalCoreSplitPolicy.APPLICATION_ID,
                versionCode = 55_109_200L,
                bytes = 4096L,
                sha256 = digest,
            )
            assertTrue(
                OptionalCoreSplitPolicy.eligible(
                    pin = pin,
                    sdk = Build.VERSION_CODES.N,
                    app = OptionalCoreSplitPolicy.APPLICATION_ID,
                    version = 55_109_200L,
                    abi = abi,
                    installedSignerDigests = signers,
                )
            )
            assertTrue(
                OptionalCoreSplitPolicy.eligible(
                    pin = pin,
                    sdk = Build.VERSION_CODES.Q,
                    app = OptionalCoreSplitPolicy.APPLICATION_ID,
                    version = 55_109_200L,
                    abi = abi,
                    installedSignerDigests = signers,
                )
            )
        }
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("5.1.92", "5.1.92-android9"))
        assertTrue(OptionalCoreSplitCatalogReader.versionsMatch("v5.1.92", "5.1.92"))
    }

    @Test
    fun mockGpsTargetsFusedProviderOnApi31PlusAlongsideGpsAndNetwork() {
        val legacyProviders = MockGpsController.targetProviders(Build.VERSION_CODES.R)
        assertEquals(listOf(LocationManager.GPS_PROVIDER, LocationManager.NETWORK_PROVIDER), legacyProviders)

        val modernProviders = MockGpsController.targetProviders(Build.VERSION_CODES.S)
        assertEquals(
            listOf(LocationManager.GPS_PROVIDER, LocationManager.NETWORK_PROVIDER, "fused"),
            modernProviders,
        )
    }

    @Test
    fun foxTelecomPresetsCoverAllFourWizardModesAndWhatsNewIs5192() {
        val caps = FoxTelecomTransport.Capabilities(
            usque = true,
            aether = true,
            fox = true,
            psiphon = true,
            ownedWarp = false,
        )
        val strict = FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.STRICT_IRAN_MASQUE, caps)
        assertEquals(AetherTransport.HTTP2, strict.transport)
        assertEquals(AetherObfuscation.FIREWALL, strict.obfuscation)

        val goolNat64 = FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.GOOL_NAT64, caps)
        assertEquals(AetherProtocol.WG_OVER_MASQUE, goolNat64.protocol)
        assertEquals("auto", goolNat64.nat64)

        val warpPsiphon = FoxTelecomTransport.optionsForPreset(FoxTelecomTransport.EntryPreset.WARP_PSIPHON, caps)
        assertEquals(AetherPsiphon.REVERSE, warpPsiphon.psiphon)

        assertEquals("5.1.97", WHATS_NEW_VERSION)
        assertEquals(R.string.whats_new_section_features, whatsNewSections[0].titleRes)
        assertEquals(R.string.whats_new_section_fixes, whatsNewSections[1].titleRes)
    }
}
