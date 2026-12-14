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
    private const val PREF_WARP_CHAINING_ENABLED = "fox_telecom_warp_chaining_enabled"
    private const val PREF_NAT64 = "fox_telecom_nat64"
    private const val PREF_OPENER = "fox_telecom_opener"
    private const val PREF_FRAGMENT = "fox_telecom_fragment"
    private const val PREF_FRAGMENT_SIZE = "fox_telecom_fragment_size"
    private const val PREF_FRAGMENT_DELAY = "fox_telecom_fragment_delay"

    val CURATED_MASQUE_SNIS = listOf(
        "chatgpt.com",
        "grok.com",
        "android.chat.openai.com",
        "openai.com",
    )

    enum class EntryPreset {
        NORMAL,
        STRICT_IRAN_MASQUE,
        BARE_WARP,
        TLS_FRAGMENT_SNI,
        PROTON_WARP_CHAIN,
        GOOL_NAT64,
        WARP_PSIPHON,
    }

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
        val nat64: String? = null,
        val opener: String? = null,
        val fragment: Boolean = false,
        val fragmentSize: String? = null,
        val fragmentDelay: String? = null,
        val chainFox: Boolean? = null,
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

    fun isWarpChainingEnabled(): Boolean =
        MmkvManager.decodeSettingsBool(PREF_WARP_CHAINING_ENABLED, false)

    fun setWarpChainingEnabled(enabled: Boolean) {
        MmkvManager.encodeSettings(PREF_WARP_CHAINING_ENABLED, enabled)
    }

    fun optionsForPreset(preset: EntryPreset, caps: Capabilities): Options = when (preset) {
        EntryPreset.NORMAL -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP3,
            scanMode = AetherScanMode.TURBO,
            obfuscation = AetherObfuscation.AUTO,
            psiphon = AetherPsiphon.OFF,
        )
        EntryPreset.STRICT_IRAN_MASQUE -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP2,
            scanMode = AetherScanMode.VERIFIED,
            obfuscation = AetherObfuscation.FIREWALL,
            masqueSni = AppConfig.AETHER_MASQUE_SNI,
            psiphon = AetherPsiphon.OFF,
            opener = "auto",
        )
        EntryPreset.BARE_WARP -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP2,
            scanMode = AetherScanMode.TURBO,
            obfuscation = AetherObfuscation.FIREWALL,
            masqueSni = AppConfig.AETHER_MASQUE_SNI,
            psiphon = AetherPsiphon.OFF,
            chainFox = false,
        )
        EntryPreset.TLS_FRAGMENT_SNI -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP2,
            scanMode = AetherScanMode.VERIFIED,
            obfuscation = AetherObfuscation.FIREWALL,
            masqueSni = AppConfig.AETHER_MASQUE_SNI,
            psiphon = AetherPsiphon.OFF,
            opener = "auto",
            fragment = true,
            fragmentSize = "10-50",
            fragmentDelay = "10-20",
        )
        EntryPreset.PROTON_WARP_CHAIN -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP2,
            scanMode = AetherScanMode.BALANCED,
            obfuscation = AetherObfuscation.FIREWALL,
            masqueSni = AppConfig.AETHER_MASQUE_SNI,
            psiphon = AetherPsiphon.OFF,
            chainFox = caps.fox,
        )
        EntryPreset.GOOL_NAT64 -> Options(
            protocol = if (caps.aether) AetherProtocol.WG_OVER_MASQUE else AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP3,
            scanMode = AetherScanMode.BALANCED,
            obfuscation = AetherObfuscation.GFW,
            psiphon = AetherPsiphon.OFF,
            nat64 = "auto",
            opener = "auto",
        )
        EntryPreset.WARP_PSIPHON -> Options(
            protocol = AetherProtocol.MASQUE,
            transport = AetherTransport.HTTP2,
            scanMode = AetherScanMode.BALANCED,
            obfuscation = AetherObfuscation.FIREWALL,
            psiphon = if (caps.psiphon) AetherPsiphon.REVERSE else AetherPsiphon.OFF,
            psiphonMode = AetherPsiphonMode.CDN,
        )
    }

    fun resolveUpstreamAetherCore(
        context: Context,
        listenPort: Int = AetherCoreManager.socksPort,
    ): AetherCore? {
        val caps = capabilities(context)
        if (!caps.anyWarpOrMasque && !caps.psiphon) return null
        val savedGuid = MmkvManager.decodeSettingsString(PREF_WARP_PROFILE_GUID)
        val savedProfile = savedGuid?.let { MmkvManager.decodeServerConfig(it) }
            ?.takeIf { it.configType == EConfigType.AETHER }
        val profile = savedProfile ?: buildProfile(loadOptions(caps), caps)
        return AetherCore.of(profile, listenPort)
    }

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
        val nat64 = MmkvManager.decodeSettingsString(PREF_NAT64)?.takeIf { it.isNotBlank() }
        val opener = MmkvManager.decodeSettingsString(PREF_OPENER)?.takeIf { it.isNotBlank() }
        val fragment = MmkvManager.decodeSettingsBool(PREF_FRAGMENT, false)
        val fragmentSize = MmkvManager.decodeSettingsString(PREF_FRAGMENT_SIZE)?.takeIf { it.isNotBlank() }
        val fragmentDelay = MmkvManager.decodeSettingsString(PREF_FRAGMENT_DELAY)?.takeIf { it.isNotBlank() }
        return Options(
            protocol = protocol,
            transport = transport,
            scanMode = scanMode,
            obfuscation = obfuscation,
            masqueSni = masqueSni,
            psiphon = psiphon,
            psiphonMode = psiphonMode,
            psiphonCdnSets = cdnSets,
            nat64 = nat64,
            opener = opener,
            fragment = fragment,
            fragmentSize = fragmentSize,
            fragmentDelay = fragmentDelay,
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
        MmkvManager.encodeSettings(PREF_NAT64, options.nat64.orEmpty())
        MmkvManager.encodeSettings(PREF_OPENER, options.opener.orEmpty())
        MmkvManager.encodeSettings(PREF_FRAGMENT, options.fragment)
        MmkvManager.encodeSettings(PREF_FRAGMENT_SIZE, options.fragmentSize.orEmpty())
        MmkvManager.encodeSettings(PREF_FRAGMENT_DELAY, options.fragmentDelay.orEmpty())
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
            aetherNat64 = options.nat64,
            aetherOpener = options.opener,
            aetherFragment = if (options.fragment) true else null,
            aetherFragmentSize = if (options.fragment) options.fragmentSize else null,
            aetherFragmentDelay = if (options.fragment) options.fragmentDelay else null,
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
