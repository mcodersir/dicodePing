package com.v2ray.ang.core

import com.google.gson.JsonArray
import com.google.gson.JsonObject

/** App-owned Xray routing only. Imported Xray/sing-box JSON must retain its own behavior. */
internal object ConnectionAdBlock {
    const val SETTING = "pref_connection_modules_ad_block"

    enum class ProfilePath { BuiltInXray, ManagedFox, ImportedJson, Measurement }

    data class Plan(val domainRules: List<String>, val dnsHosts: Map<String, List<String>>)

    private val domainRules = listOf(
        "adnxs.com",
        "adservice.google.com",
        "adsrvr.org",
        "doubleclick.net",
        "googleadservices.com",
        "googlesyndication.com",
    ).map { "domain:$it" }
    private val deny = listOf("0.0.0.0", "::")
    private val plan = Plan(domainRules, domainRules.associateWith { deny })

    fun plan(enabled: Boolean, path: ProfilePath): Plan? =
        plan.takeIf { enabled && (path == ProfilePath.BuiltInXray || path == ProfilePath.ManagedFox) }

    /**
     * Adds the same DNS/routing policy to Fox's generated Xray bridge, not an imported helper.
     * Preserve the order and contents of existing rules and DNS servers.
     */
    fun applyToManagedBridge(json: JsonObject, enabled: Boolean, path: ProfilePath, blockTag: String) {
        val active = plan(enabled, path) ?: return
        if (path != ProfilePath.ManagedFox) return
        val outbounds = json.getAsJsonArray("outbounds") ?: return
        if (outbounds.none { element ->
                element.isJsonObject && element.asJsonObject.get("tag")?.asString == blockTag &&
                    element.asJsonObject.get("protocol")?.asString == "blackhole"
            }) return
        val routing = json.getAsJsonObject("routing") ?: return
        val rules = routing.getAsJsonArray("rules") ?: return
        val dns = json.getAsJsonObject("dns") ?: return
        val hosts = dns.getAsJsonObject("hosts") ?: JsonObject()
        active.dnsHosts.forEach { (domain, addresses) ->
            hosts.add(domain, JsonArray().apply { addresses.forEach { add(it) } })
        }
        dns.add("hosts", hosts)
        routing.add("rules", JsonArray().apply {
            add(JsonObject().apply {
                addProperty("type", "field")
                add("domain", JsonArray().apply { active.domainRules.forEach { add(it) } })
                addProperty("outboundTag", blockTag)
            })
            rules.forEach { add(it) }
        })
    }
}
