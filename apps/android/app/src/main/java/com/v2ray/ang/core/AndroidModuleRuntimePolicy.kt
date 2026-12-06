package com.v2ray.ang.core

import com.google.gson.JsonObject
import com.v2ray.ang.AppConfig
import com.v2ray.ang.dto.V2rayConfig
import com.v2ray.ang.dto.V2rayConfig.RoutingBean.RulesBean

/** Read-only cutover: shipped UI still owns the legacy MMKV flags. No migration or writes here. */
internal object AndroidModuleRuntimePolicy {
    fun snapshot(read: (String) -> Boolean) = AndroidManagedModules.Snapshot(
        0,
        AndroidManagedModules.legacyValues(read),
    )

    // Kept independent from mandatory startup health. Re-read before launching the optional probe.
    fun postConnectCheck(read: (String) -> Boolean): Boolean = read(AndroidManagedModules.LEGACY_DIAGNOSTIC_KEY)

    fun mode(vpn: Boolean, root: Boolean) = when {
        root -> AndroidManagedModules.Mode.Root
        vpn -> AndroidManagedModules.Mode.Vpn
        else -> AndroidManagedModules.Mode.ProxyOnly
    }

    fun generatedXray(
        scope: AndroidManagedModules.Scope, snapshot: AndroidManagedModules.Snapshot,
        exceptions: ModuleDomainExceptions514.Families = ModuleDomainExceptions514.Families.Empty,
    ): ConnectionAdBlock.Plan? {
        if (scope.path != AndroidManagedModules.PathKind.GeneratedXray || !scope.blockRouteAvailable) return null
        // Root already used these legacy rules. Preserve that behavior without
        // qualifying root for any new Module Manager setting or write.
        if (scope.mode == AndroidManagedModules.Mode.Root) {
            return with(snapshot.values) {
                ConnectionAdBlock.plan(ads, ConnectionAdBlock.ProfilePath.BuiltInXray, trackers, udp443)
            }
        }
        return AndroidManagedModules.generatedRoutingPlan(scope, snapshot, exceptions)
    }

    fun applyToGeneratedXray(
        config: V2rayConfig, modules: AndroidManagedModules.Snapshot, scope: AndroidManagedModules.Scope,
        exceptions: ModuleDomainExceptions514.Families,
    ): AndroidModuleLifecycle514.Evidence {
        val active = generatedXray(scope, modules, exceptions)
        val insertedDomains = active?.domainRules.orEmpty()
        if (active != null && insertedDomains.isNotEmpty()) {
            config.dns?.let { dns -> dns.hosts = dns.hosts.orEmpty() + active.dnsHosts }
            config.routing.rules.add(
                0,
                RulesBean(domain = insertedDomains, outboundTag = AppConfig.TAG_BLOCKED),
            )
        }
        if (active?.blockUdp443 == true) {
            prioritizeGeneratedUdp443Block(config.routing.rules, AppConfig.TAG_BLOCKED)
        }
        return AndroidModuleLifecycle514.Evidence.forGeneratedXray(scope, modules.values, insertedDomains)
    }

    /** Xray uses first-match routing. A conditional or shadowed block is not enough. */
    fun prioritizeGeneratedUdp443Block(rules: MutableList<RulesBean>, blockTag: String) {
        val unconditional = RulesBean(network = "udp", port = "443", outboundTag = blockTag)
        val match = rules.indexOf(unconditional)
        if (match == 0) return
        val block = if (match < 0) unconditional else rules.removeAt(match)
        rules.add(0, block)
    }

    fun managedFoxCopy(
        scope: AndroidManagedModules.Scope,
        snapshot: AndroidManagedModules.Snapshot,
        generated: JsonObject,
        blockTag: String,
    ): ConnectionAdBlock.BridgeCopy? {
        if (scope.path != AndroidManagedModules.PathKind.ManagedFoxBridge || !scope.blockRouteAvailable) return null
        val values = snapshot.values
        if (!values.ads && !values.trackers && !values.udp443) return null
        // Optional policy does not add a second UDP/443 layer when the generated
        // Fox bridge already has an unconditional block. It also cannot lift it.
        val alreadyBlocked = generated.getAsJsonObject("routing")?.getAsJsonArray("rules")?.any { rule ->
            rule.isJsonObject && rule.asJsonObject.let { row ->
                row.string("network") == "udp" && row.string("port") == "443" &&
                    row.string("outboundTag") == blockTag &&
                    row.keySet() == setOf("type", "network", "port", "outboundTag")
            }
        } == true
        val effective = if (alreadyBlocked && values.udp443) snapshot.copy(values = values.copy(udp443 = false)) else snapshot
        if (scope.mode != AndroidManagedModules.Mode.Root) {
            return AndroidManagedModules.managedFoxBridgeCopy(scope, effective, generated, blockTag)
        }
        if (effective.values == AndroidManagedModules.Values(postConnectCheck = values.postConnectCheck)) return null
        val copy = generated.deepCopy()
        with(effective.values) {
            ConnectionAdBlock.applyToManagedBridge(copy, ads, ConnectionAdBlock.ProfilePath.ManagedFox, blockTag, trackers, udp443)
        }
        // Root keeps its pre-existing rules, but never emits managed-domain evidence.
        return if (copy == generated) null else ConnectionAdBlock.BridgeCopy(copy, emptyList())
    }

    private fun JsonObject.string(key: String): String? =
        get(key)?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isString }?.asString
}
