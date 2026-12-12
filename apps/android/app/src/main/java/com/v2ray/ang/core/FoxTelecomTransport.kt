package com.v2ray.ang.core

import android.content.Context
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.AetherObfuscation
import com.v2ray.ang.enums.AetherProtocol
import com.v2ray.ang.enums.AetherPsiphon
import com.v2ray.ang.enums.AetherPsiphonCdnSet
import com.v2ray.ang.enums.AetherPsiphonMode
import com.v2ray.ang.enums.AetherScanMode
import com.v2ray.ang.enums.AetherTransport
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

/**
 * Exposes bundled WARP, Usque (MASQUE H3/H2), Aether (gool/scan/obfuscation/SNI),
 * and Psiphon (Chain / Direct / CDN Fronting) directly for Fox telecom/Irancell fallback.
 */
internal object FoxTelecomTransport {
    private const val PREF_PROTOCOL = "fox_telecom_protocol"
    private const val PREF_TRANSPORT = "fox_telecom_transport"
    private const val PREF_SCAN_MODE = "fox_telecom_scan_mode"
    private const val PREF_OBFUSCATION = "fox_telecom_obfuscation"
    private const val PREF_MASQUE_SNI = "fox_telecom_masque_sni"
    private const val PREF_PSIPHON = "fox_telecom_psiphon"
    private const val PREF_PSIPHON_MODE = "fox_telecom_psiphon_mode"
    private const val PREF_PSIPHON_CDN_SETS = "fox_telecom_psiphon_cdn_sets"
    private const val PREF_WARP_PROFILE_GUID = "fox_telecom_warp_profile_guid"

    data class Capabilities(
        val usque: Boolean,
        val aether: Boolean,
        val fox: Boolean,
        val psiphon: Boolean,
        val ownedWarp: Boolean,
    ) {
        val anyWarpOrMasque: Boolean get() = usque || aether || ownedWarp
        val anyCore: Boolean get() = anyWarpOrMasque || fox || psiphon
    }

    data class Options(
        val protocol: AetherProtocol = AetherProtocol.MASQUE,
        val transport: AetherTransport = AetherTransport.HTTP3,
        val scanMode: AetherScanMode = AetherScanMode.TURBO,
        val obfuscation: AetherObfuscation = AetherObfuscation.AUTO,
        val masqueSni: String = AppConfig.AETHER_MASQUE_SNI,
        val psiphon: AetherPsiphon = AetherPsiphon.OFF,
        val psiphonMode: AetherPsiphonMode = AetherPsiphonMode.AUTO,
        val psiphonCdnSets: Set<AetherPsiphonCdnSet> = setOf(
            AetherPsiphonCdnSet.CLOUDFLARE,
            AetherPsiphonCdnSet.CLOUDFRONT,
        ),
    )

    data class TestOutcome(
        val ok: Boolean,
        val delayMs: Long? = null,
        val endpoint: String? = null,
        val error: String? = null,
    )

    fun capabilities(context: Context): Capabilities = Capabilities(
        usque = AetherCoreManager.isUsqueSupported(context),
        aether = AetherCoreManager.isAetherBinarySupported(context),
        fox = AetherCoreManager.isFoxSupported(context),
        psiphon = AetherCoreManager.isPsiphonSupported(context),
        ownedWarp = FoxWarpInstall.pinnedDigest(context) != null,
    )

    fun loadOptions(caps: Capabilities): Options {
        val defaultProtocol = if (caps.aether || caps.usque) AetherProtocol.MASQUE else AetherProtocol.WIREGUARD
        val protocol = MmkvManager.decodeSettingsString(PREF_PROTOCOL)
            ?.let(AetherProtocol::fromString) ?: defaultProtocol
        val transport = MmkvManager.decodeSettingsString(PREF_TRANSPORT)
            ?.let(AetherTransport::fromString) ?: AetherTransport.HTTP3
        val scanMode = MmkvManager.decodeSettingsString(PREF_SCAN_MODE)
            ?.let(AetherScanMode::fromString) ?: AetherScanMode.TURBO
        val obfuscation = MmkvManager.decodeSettingsString(PREF_OBFUSCATION)
            ?.let(AetherObfuscation::fromString) ?: AetherObfuscation.AUTO
        val masqueSni = MmkvManager.decodeSettingsString(PREF_MASQUE_SNI)
            ?.trim()?.ifEmpty { AppConfig.AETHER_MASQUE_SNI } ?: AppConfig.AETHER_MASQUE_SNI
        val psiphon = if (caps.psiphon) {
            MmkvManager.decodeSettingsString(PREF_PSIPHON)?.let(AetherPsiphon::fromString) ?: AetherPsiphon.OFF
        } else {
            AetherPsiphon.OFF
        }
        val psiphonMode = MmkvManager.decodeSettingsString(PREF_PSIPHON_MODE)
            ?.let(AetherPsiphonMode::fromString) ?: AetherPsiphonMode.AUTO
        val savedSets = MmkvManager.decodeSettingsString(PREF_PSIPHON_CDN_SETS)
        val cdnSets = if (savedSets == null) {
            setOf(AetherPsiphonCdnSet.CLOUDFLARE, AetherPsiphonCdnSet.CLOUDFRONT)
        } else {
            AetherPsiphonCdnSet.parse(savedSets).toSet()
        }
        return Options(
            protocol = protocol,
            transport = transport,
            scanMode = scanMode,
            obfuscation = obfuscation,
            masqueSni = masqueSni,
            psiphon = psiphon,
            psiphonMode = psiphonMode,
            psiphonCdnSets = cdnSets,
        )
    }

    fun saveOptions(options: Options) {
        MmkvManager.encodeSettings(PREF_PROTOCOL, options.protocol.type)
        MmkvManager.encodeSettings(PREF_TRANSPORT, options.transport.type)
        MmkvManager.encodeSettings(PREF_SCAN_MODE, options.scanMode.type)
        MmkvManager.encodeSettings(PREF_OBFUSCATION, options.obfuscation.type)
        MmkvManager.encodeSettings(PREF_MASQUE_SNI, options.masqueSni.trim().ifEmpty { AppConfig.AETHER_MASQUE_SNI })
        MmkvManager.encodeSettings(PREF_PSIPHON, options.psiphon.type)
        MmkvManager.encodeSettings(PREF_PSIPHON_MODE, options.psiphonMode.type)
        MmkvManager.encodeSettings(
            PREF_PSIPHON_CDN_SETS,
            AetherPsiphonCdnSet.join(options.psiphonCdnSets).orEmpty(),
        )
    }

    fun buildProfile(options: Options, caps: Capabilities): ProfileItem {
        val cdnJoined = AetherPsiphonCdnSet.join(options.psiphonCdnSets)
        val useUsqueOnly = !caps.aether && caps.usque && options.psiphon == AetherPsiphon.OFF
        val remarks = buildString {
            append("DicodePing WARP · ")
            append(options.protocol.type.uppercase())
            if (options.protocol.overMasque) {
                append(" ")
                append(options.transport.type.uppercase())
            }
            if (options.psiphon != AetherPsiphon.OFF) {
                append(" + Psiphon(")
                append(options.psiphon.type)
                append(")")
            }
        }
        return ProfileItem(
            configType = EConfigType.AETHER,
            remarks = remarks,
            aetherProtocol = if (useUsqueOnly) AetherProtocol.MASQUE.type else options.protocol.type,
            aetherTransport = options.transport.type,
            aetherScanMode = options.scanMode.type,
            aetherObfuscation = options.obfuscation.type,
            aetherMasqueSni = options.masqueSni.trim().ifEmpty { AppConfig.AETHER_MASQUE_SNI },
            aetherPsiphon = options.psiphon.type,
            aetherPsiphonMode = options.psiphonMode.type,
            aetherPsiphonCdnSets = cdnJoined,
            aetherPsiphonBundledList = true,
            aetherCommand = if (useUsqueOnly) {
                buildList {
                    add("aether")
                    add("--usque")
                    add("--masque-sni")
                    add(options.masqueSni.trim().ifEmpty { AppConfig.AETHER_MASQUE_SNI })
                    if (options.transport == AetherTransport.HTTP2) add("--h2")
                }.joinToString(" ")
            } else {
                null
            },
        )
    }

    fun syncProfile(context: Context, options: Options): String {
        saveOptions(options)
        val caps = capabilities(context)
        val existingGuid = MmkvManager.decodeSettingsString(PREF_WARP_PROFILE_GUID)
            ?.takeIf { it.isNotBlank() && MmkvManager.decodeServerConfig(it)?.configType == EConfigType.AETHER }
            .orEmpty()
        val profile = buildProfile(options, caps)
        val storedGuid = MmkvManager.encodeServerConfig(existingGuid, profile)
        MmkvManager.encodeSettings(PREF_WARP_PROFILE_GUID, storedGuid)
        return storedGuid
    }

    suspend fun testAndScan(context: Context, options: Options): TestOutcome = withContext(Dispatchers.IO) {
        val caps = capabilities(context)
        if (!caps.anyWarpOrMasque && !caps.psiphon) {
            return@withContext TestOutcome(ok = false, error = "No WARP/MASQUE/Aether core binary found")
        }
        val guid = syncProfile(context, options)
        val profile = MmkvManager.decodeServerConfig(guid) ?: buildProfile(options, caps)
        val scanResult = if (caps.aether) {
            runCatching { AetherScanner.scan(context, profile) }.getOrNull()
        } else {
            null
        }
        val testUrl = SettingsManager.getDelayTestUrl()
        val delay = runCatching { AetherDelayTester.measure(context, guid, profile, testUrl) }.getOrDefault(-1L)
        if (delay > 0L) {
            TestOutcome(
                ok = true,
                delayMs = delay,
                endpoint = scanResult?.endpoint?.toString(),
            )
        } else {
            TestOutcome(
                ok = false,
                endpoint = scanResult?.endpoint?.toString(),
                error = "Connection test timed out or failed",
            )
        }
    }
}
