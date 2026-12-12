package com.v2ray.ang.core

import com.google.gson.JsonArray
import com.google.gson.JsonObject
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.V2rayConfig
import com.v2ray.ang.dto.V2rayConfig.RoutingBean.RulesBean

/** App-owned Xray routing only. Imported Xray/sing-box JSON must retain its own behavior. */
internal object ConnectionAdBlock {
    const val SETTING = "pref_connection_modules_ad_block"
    const val TRACKERS_SETTING = "pref_connection_modules_tracker_block"
    const val UDP443_SETTING = "pref_connection_modules_udp443_block"
    const val THREAT_SETTING = "pref_connection_modules_threat_protection"
    const val IPV6_GUARD_SETTING = "pref_connection_modules_ipv6_guard"
    const val IRAN_ROUTING_SETTING = "pref_connection_modules_iran_routing"
    const val LAN_ACCESS_SETTING = "pref_connection_modules_lan_access"

    data class ExtraValues(
        val threatProtection: Boolean = false,
        val ipv6Guard: Boolean = false,
        val iranRouting: Boolean = false,
        val lanAccess: Boolean = false,
        val includeGeoIpIr: Boolean = false,
    ) {
        val anyEnabled: Boolean get() = threatProtection || ipv6Guard || iranRouting || lanAccess
    }

    val threatFamilies = listOf(
        "authedmine.com", "coin-hive.com", "coinhive.com", "coinimp.com",
        "crypto-loot.com", "cryptoloot.pro", "jsecoin.com", "minero.cc",
        "ppoi.org", "webminepool.com",
    )

    val localPrivateCidrs = listOf(
        "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16",
        "169.254.0.0/16", "fc00::/7", "fe80::/10",
    )

    enum class ProfilePath { BuiltInXray, ManagedFox, ImportedJson, Measurement }

    data class Plan(val domainRules: List<String>, val dnsHosts: Map<String, List<String>>, val blockUdp443: Boolean)

    data class BridgeCopy(val config: JsonObject, val insertedDomains: List<String>)

    // Stable bit positions in persisted settings: never reorder/reuse entries.
    // Generic CDNs, identity endpoints and YouTube video delivery are intentionally absent.
    val adFamilies = listOf(
        "aax.amazon-adsystem.com", "adnxs.com", "ads.pubmatic.com", "adservice.google.com",
        "adsrvr.org", "doubleclick.net", "googleadservices.com", "googlesyndication.com",
    )
    val trackerFamilies = listOf(
        "app-measurement.com", "browser-intake-datadoghq.com", "google-analytics.com",
        "hotjar.io", "metrics.icloud.com", "segment.io",
    )
    val families = adFamilies + trackerFamilies
    private val deny = listOf("0.0.0.0", "::")

    fun plan(enabled: Boolean, path: ProfilePath, trackers: Boolean = false, udp443: Boolean = false,
             exceptions: ModuleDomainExceptions514.Families = ModuleDomainExceptions514.Families.Empty): Plan? {
        if (path != ProfilePath.BuiltInXray && path != ProfilePath.ManagedFox) return null
        if (!enabled && !trackers && !udp443) return null
        val domains = families.mapIndexedNotNull { i, name ->
            val categoryEnabled = if (i < adFamilies.size) enabled else trackers
            val omitted = path == ProfilePath.BuiltInXray && exceptions.contains(i)
            if (categoryEnabled && !omitted) "domain:$name" else null
        }
        if (domains.isEmpty() && !udp443) return null
        return Plan(domains, domains.associateWith { deny }, udp443)
    }

    /**
     * Adds the same DNS/routing policy to Fox's generated Xray bridge, not an imported helper.
     * Preserve the order and contents of existing rules and DNS servers.
     */
    fun applyToManagedBridge(
        json: JsonObject, enabled: Boolean, path: ProfilePath, blockTag: String,
        trackers: Boolean = false, udp443: Boolean = false,
    ): List<String> {
        val active = plan(enabled, path, trackers, udp443) ?: return emptyList()
        if (path != ProfilePath.ManagedFox) return emptyList()
        val outbounds = json.getAsJsonArray("outbounds") ?: return emptyList()
        if (outbounds.none { element ->
                element.isJsonObject && element.asJsonObject.get("tag")?.asString == blockTag &&
                    element.asJsonObject.get("protocol")?.asString == "blackhole"
            }) return emptyList()
        val routing = json.getAsJsonObject("routing") ?: return emptyList()
        val rules = routing.getAsJsonArray("rules") ?: return emptyList()
        if (active.dnsHosts.isNotEmpty()) json.getAsJsonObject("dns")?.let { dns ->
            val hosts = dns.getAsJsonObject("hosts") ?: JsonObject()
            active.dnsHosts.forEach { (domain, addresses) ->
                hosts.add(domain, JsonArray().apply { addresses.forEach { add(it) } })
            }
            dns.add("hosts", hosts)
        }
        routing.add("rules", JsonArray().apply {
            if (active.domainRules.isNotEmpty()) add(JsonObject().apply {
                addProperty("type", "field")
                add("domain", JsonArray().apply { active.domainRules.forEach { add(it) } })
                addProperty("outboundTag", blockTag)
            })
            if (active.blockUdp443 && rules.none { element ->
                    element.isJsonObject && element.asJsonObject.let {
                        it.get("network")?.takeIf { v -> v.isJsonPrimitive }?.asString == "udp" &&
                            it.get("port")?.takeIf { v -> v.isJsonPrimitive }?.asString == "443" &&
                            it.get("outboundTag")?.takeIf { v -> v.isJsonPrimitive }?.asString == blockTag
                    }
                }) add(JsonObject().apply {
                addProperty("type", "field")
                addProperty("network", "udp")
                addProperty("port", "443")
                addProperty("outboundTag", blockTag)
            })
            rules.forEach { add(it) }
        })
        return active.domainRules
    }

    fun applyExtraModulesToGeneratedXray(
        config: V2rayConfig,
        scope: AndroidManagedModules.Scope,
        extra: ExtraValues,
    ) {
        if (!extra.anyEnabled || scope.path != AndroidManagedModules.PathKind.GeneratedXray ||
            scope.mode !in setOf(AndroidManagedModules.Mode.Vpn, AndroidManagedModules.Mode.ProxyOnly)
        ) return
        if (scope.blockRouteAvailable && extra.threatProtection) {
            val domains = threatFamilies.map { "domain:$it" }
            config.dns?.let { dns -> dns.hosts = dns.hosts.orEmpty() + domains.associateWith { deny } }
            config.routing.rules.add(0, RulesBean(domain = domains, outboundTag = AppConfig.TAG_BLOCKED))
        }
        if (extra.iranRouting) {
            if (extra.includeGeoIpIr) {
                config.routing.rules.add(0, RulesBean(ip = listOf("geoip:ir"), outboundTag = AppConfig.TAG_DIRECT))
            }
            config.routing.rules.add(0, RulesBean(domain = listOf("domain:ir"), outboundTag = AppConfig.TAG_DIRECT))
        }
        if (extra.lanAccess) {
            config.routing.rules.add(0, RulesBean(ip = localPrivateCidrs, outboundTag = AppConfig.TAG_DIRECT))
        }
        if (scope.blockRouteAvailable && extra.ipv6Guard) {
            config.dns = config.dns?.copy(queryStrategy = "UseIPv4")
            if (config.routing.rules.none {
                    it.outboundTag == AppConfig.TAG_BLOCKED && it.ip?.contains("::/0") == true
                }
            ) {
                config.routing.rules.add(RulesBean(ip = listOf("::/0"), outboundTag = AppConfig.TAG_BLOCKED))
            }
        }
    }

    fun applyExtraModulesToManagedBridge(
        json: JsonObject,
        scope: AndroidManagedModules.Scope,
        extra: ExtraValues,
        blockTag: String = AppConfig.TAG_BLOCKED,
        directTag: String = AppConfig.TAG_DIRECT,
    ) {
        if (!extra.anyEnabled || scope.path != AndroidManagedModules.PathKind.ManagedFoxBridge ||
            scope.mode !in setOf(AndroidManagedModules.Mode.Vpn, AndroidManagedModules.Mode.ProxyOnly)
        ) return
        val routing = json.getAsJsonObject("routing") ?: return
        val rules = routing.getAsJsonArray("rules") ?: return
        val updated = JsonArray()
        if (extra.lanAccess) {
            updated.add(JsonObject().apply {
                addProperty("type", "field")
                add("ip", JsonArray().apply { localPrivateCidrs.forEach { add(it) } })
                addProperty("outboundTag", directTag)
            })
        }
        if (extra.iranRouting) {
            updated.add(JsonObject().apply {
                addProperty("type", "field")
                add("domain", JsonArray().apply { add("domain:ir") })
                addProperty("outboundTag", directTag)
            })
            if (extra.includeGeoIpIr) {
                updated.add(JsonObject().apply {
                    addProperty("type", "field")
                    add("ip", JsonArray().apply { add("geoip:ir") })
                    addProperty("outboundTag", directTag)
                })
            }
        }
        if (scope.blockRouteAvailable && extra.threatProtection) {
            val domains = threatFamilies.map { "domain:$it" }
            json.getAsJsonObject("dns")?.let { dns ->
                val hosts = dns.getAsJsonObject("hosts") ?: JsonObject()
                domains.forEach { domain -> hosts.add(domain, JsonArray().apply { deny.forEach { add(it) } }) }
                dns.add("hosts", hosts)
            }
            updated.add(JsonObject().apply {
                addProperty("type", "field")
                add("domain", JsonArray().apply { domains.forEach { add(it) } })
                addProperty("outboundTag", blockTag)
            })
        }
        rules.forEach { updated.add(it) }
        if (scope.blockRouteAvailable && extra.ipv6Guard) {
            json.getAsJsonObject("dns")?.addProperty("queryStrategy", "UseIPv4")
            updated.add(JsonObject().apply {
                addProperty("type", "field")
                add("ip", JsonArray().apply { add("::/0") })
                addProperty("outboundTag", blockTag)
            })
        }
        routing.add("rules", updated)
    }
}
