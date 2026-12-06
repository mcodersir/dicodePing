package com.v2ray.ang.core

import com.google.gson.JsonArray
import com.google.gson.JsonObject

/** App-owned Xray routing only. Imported Xray/sing-box JSON must retain its own behavior. */
internal object ConnectionAdBlock {
    const val SETTING = "pref_connection_modules_ad_block"
    const val TRACKERS_SETTING = "pref_connection_modules_tracker_block"
    const val UDP443_SETTING = "pref_connection_modules_udp443_block"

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
}
