package com.v2ray.ang.core

import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.google.gson.JsonParser
import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.PathKind
import com.v2ray.ang.core.AndroidManagedModules.Scope
import com.v2ray.ang.core.AndroidManagedModules.Values

/** Catalog metadata never grants route ownership or permission; runtime adapters supply evidence. */
internal class AndroidModuleCatalogPolicy514 private constructor(private val entries: Map<String, Entry>) {
    private data class Rule(
        val platforms: Set<String>?, val modes: Set<String>?, val ownership: Set<String>?,
        val cores: Set<String>?, val capabilities: Set<String>, val result: String,
    )
    private data class Entry(
        val dependencies: Set<String>, val conflicts: Set<String>, val support: List<Rule>,
        val reconnect: String, val offlineAction: Boolean, val developerLocationFixture: Boolean,
        val checkHistoryAction: Boolean, val troubleshootAction: Boolean, val batterySaverAction: Boolean, val smartAction: Boolean, val lanAction: Boolean,
    )

    fun capability(scope: Scope, module: Module): Outcome {
        val mode = when (scope.mode) {
            Mode.Vpn -> "tun"
            Mode.ProxyOnly -> "proxy_only"
            else -> return Outcome.UnsupportedMode
        }
        if (scope.path == PathKind.Measurement) return Outcome.UnsupportedPath
        val diagnostic = module == Module.PostConnectCheck
        if (!diagnostic && scope.path in setOf(PathKind.ImportedJson, PathKind.ProxyChain)) {
            return Outcome.ReadOnlyConfiguration
        }
        val ownership = when (scope.path) {
            PathKind.GeneratedXray -> "generated"
            PathKind.ManagedFoxBridge -> "managed_fox_bridge"
            PathKind.ImportedJson -> "imported_json"
            PathKind.ProxyChain -> "proxy_chain"
            else -> null
        }
        val core = if (scope.path in setOf(PathKind.GeneratedXray, PathKind.ManagedFoxBridge)) "xray" else null
        fun Set<String>?.accepts(value: String?) = this == null || value in this
        val entry = entries[ids.getValue(module)] ?: return Outcome.UnsupportedPath
        val row = entry.support.singleOrNull { it.platforms.accepts("android") && it.modes.accepts(mode) &&
            it.ownership.accepts(ownership) && it.cores.accepts(core) } ?: return Outcome.UnsupportedPath
        if (diagnostic && !scope.diagnosticPathAvailable) return Outcome.DiagnosticPathUnavailable
        if (!diagnostic && !scope.blockRouteAvailable) return Outcome.BlockRouteUnavailable
        val evidence = buildSet {
            // VPN is a constrained adapter mode, not a claim that a preview has OS consent.
            if (scope.mode == Mode.Vpn) add("tun_permission")
            if (core == "xray" && scope.blockRouteAvailable) add("generated_route_editor")
            if (scope.diagnosticPathAvailable) add("route_measurement_ready")
        }
        if (!evidence.containsAll(row.capabilities)) return Outcome.UnsupportedPath
        if (row.result == "already_enforced" || module == Module.Udp443 && scope.udp443AlreadyEnforced) {
            return Outcome.AlreadyEnforced
        }
        return if (entry.reconnect == "next_connection") Outcome.NextConnection else Outcome.NextReadyEvent
    }

    fun supportsOfflineConfigCheck(): Boolean {
        val entry = entries["config_validator"] ?: return false
        if (!entry.offlineAction || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull { "android" in it.platforms.orEmpty() &&
            "local_lab" in it.modes.orEmpty() } ?: return false
        return row.modes == setOf("local_lab") && row.ownership == null && row.cores == null &&
            row.capabilities == setOf("offline_structure_checker", "explicit_module_action") &&
            row.result == "code_backed"
    }

    /** Local eligibility only. Android still enforces the developer mock-location app grant. */
    fun supportsDeveloperLocationFixture(): Boolean {
        val entry = entries["location_fixture"] ?: return false
        if (!entry.developerLocationFixture || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull { "android" in it.platforms.orEmpty() &&
            "local_lab" in it.modes.orEmpty() } ?: return false
        return row.platforms == setOf("android") && row.modes == setOf("local_lab") &&
            row.ownership == null && row.cores == null &&
            row.capabilities == setOf("developer_mock_location_permission") &&
            row.result == "code_backed"
    }

    fun supportsOptionalCheckHistory(): Boolean {
        val entry = entries["connection_quality_history"] ?: return false
        if (!entry.checkHistoryAction || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull { "android" in it.platforms.orEmpty() &&
            "local_lab" in it.modes.orEmpty() } ?: return false
        return row.platforms == setOf("android") && row.modes == setOf("local_lab") &&
            row.ownership == null && row.cores == null &&
            row.capabilities == setOf("android_active_optional_check_receipt") && row.result == "code_backed"
    }

    fun supportsTroubleshootPreflight(): Boolean {
        val entry = entries["troubleshooter"] ?: return false
        if (!entry.troubleshootAction || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull { "android" in it.platforms.orEmpty() &&
            "local_lab" in it.modes.orEmpty() } ?: return false
        return row.platforms == setOf("android") && row.modes == setOf("local_lab") &&
            row.ownership == null && row.cores == null &&
            row.capabilities == setOf("android_offline_route_preflight") && row.result == "code_backed"
    }

    fun supportsBatterySaverStatus(): Boolean {
        val entry = entries["battery_saver"] ?: return false
        if (!entry.batterySaverAction || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull() ?: return false
        return row.platforms == setOf("android") && row.modes == setOf("local_lab") &&
            row.ownership == null && row.cores == null &&
            row.capabilities == setOf("android_active_optional_check_receipt") &&
            row.result == "code_backed"
    }

    fun supportsSmartReview(): Boolean = localExplicitReview("smart_engine",
        setOf("android_owned_route_smart_review", "explicit_module_action")) { it.smartAction }

    fun supportsLanPreference(): Boolean = localExplicitReview("local_network_access",
        setOf("android_saved_lan_preference", "explicit_module_action")) { it.lanAction }

    private fun localExplicitReview(id: String, capabilities: Set<String>, admitted: (Entry) -> Boolean): Boolean {
        val entry = entries[id] ?: return false
        if (!admitted(entry) || entry.reconnect != "none" ||
            entry.dependencies.isNotEmpty() || entry.conflicts.isNotEmpty()
        ) return false
        val row = entry.support.singleOrNull { "android" in it.platforms.orEmpty() } ?: return false
        return row.platforms == setOf("android") && row.modes == setOf("local_lab") &&
            row.ownership == null && row.cores == null &&
            row.capabilities == capabilities && row.result == "code_backed"
    }

    private enum class ViolationKind { Unsupported, MissingDependency, Conflict }
    private data class Violation(val module: String, val kind: ViolationKind, val related: String? = null)

    private fun graphFailures(values: Values, enforced: Set<String> = emptySet()): Set<Violation> {
        val requested = ids.filterKeys(values::get).values.toSet()
        val enabled = requested + enforced
        return requested.flatMapTo(mutableSetOf()) { id ->
            val entry = entries[id]
            if (entry == null || entry.support.none { it.platforms?.contains("android") == true }) {
                listOf(Violation(id, ViolationKind.Unsupported))
            } else {
                entry.dependencies.filterNot(enabled::contains).map { Violation(id, ViolationKind.MissingDependency, it) } +
                    entry.conflicts.filter(enabled::contains).map { Violation(id, ViolationKind.Conflict, it) }
            }
        }
    }

    /** Reject new invalid combinations, but allow a legacy invalid preference to be turned off. */
    fun permitsChange(before: Values, after: Values): Boolean =
        graphFailures(before).containsAll(graphFailures(after))

    fun eligibleValues(scope: Scope, values: Values): Values {
        val verdicts = Module.entries.associateWith { capability(scope, it) }
        val enforced = verdicts.filterValues { it == Outcome.AlreadyEnforced }.keys.map(ids::getValue).toSet()
        var effective = Module.entries.fold(values) { current, module ->
            val qualified = verdicts[module] in setOf(Outcome.NextConnection, Outcome.NextReadyEvent)
            if (qualified) current else current.with(module, false)
        }
        // Never install a broken dependency or silently resolve a conflict in favor of either side.
        // Leave unrelated qualified modules intact. Re-evaluate after dropping a dependency.
        while (true) {
            val invalid = graphFailures(effective, enforced).map(Violation::module).toSet()
            if (invalid.isEmpty()) return effective
            effective = ids.filterValues(invalid::contains).keys.fold(effective) { result, module ->
                result.with(module, false)
            }
        }
    }

    companion object {
        private val ids = mapOf(
            Module.Ads to "ad_block", Module.Trackers to "anti_tracking",
            Module.Udp443 to "udp_443_block", Module.PostConnectCheck to "connection_route_check",
        )
        val current by lazy {
            runCatching { fromJson(ModuleCatalogData514.Json) }.getOrElse { AndroidModuleCatalogPolicy514(emptyMap()) }
        }

        internal fun fromJson(json: String): AndroidModuleCatalogPolicy514 {
            fun JsonElement.strings(): Set<String>? {
                if (isJsonNull) return null
                val values = asJsonArray.map {
                    require(it.isJsonPrimitive && it.asJsonPrimitive.isString)
                    it.asString
                }
                require(values.size == values.toSet().size)
                return values.toSet()
            }
            fun JsonObject.values(key: String) = get(key).strings()
            val root = JsonParser.parseString(json).asJsonObject
            require(root.get("schema_version").asInt == 1)
            val rows = root.getAsJsonArray("modules").map { item ->
                val row = item.asJsonObject
                val id = row.get("id").asString
                require(id.matches(Regex("[a-z][a-z0-9_]{0,62}")))
                val support = row.getAsJsonArray("support").map {
                    val rule = it.asJsonObject
                    val result = rule.get("result").asString
                    require(result in setOf("code_backed", "already_enforced"))
                    Rule(rule.values("platform"), rule.values("mode"), rule.values("ownership"),
                        rule.values("core"), requireNotNull(rule.values("capabilities")), result)
                }
                val reconnect = row.get("reconnect").asString
                require(reconnect in setOf("none", "next_connection"))
                val enabled = row.getAsJsonObject("settings").getAsJsonObject("enabled")
                require(enabled.get("type").asString == "boolean" && !enabled.get("default").asBoolean)
                val offlineAction = id == "config_validator" &&
                    row.get("activation")?.asString == "explicit_action" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == emptySet<String>()
                val developerLocationFixture = id == "location_fixture" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == setOf("developer_mock_location_permission")
                val checkHistoryAction = id == "connection_quality_history" &&
                    row.get("activation")?.asString == "explicit_action" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == emptySet<String>()
                val troubleshootAction = id == "troubleshooter" &&
                    row.get("activation")?.asString == "explicit_action" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == emptySet<String>()
                val batterySaverAction = id == "battery_saver" &&
                    row.get("activation")?.asString == "explicit_action" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == emptySet<String>()
                val explicitReview = row.get("activation")?.asString == "explicit_action" &&
                    row.get("effect")?.asString == "local_lab" &&
                    row.get("lifecycle")?.asString == "lazy" &&
                    row.get("permissions")?.strings() == emptySet<String>()
                id to Entry(requireNotNull(row.values("dependencies")), requireNotNull(row.values("conflicts")),
                    support, reconnect, offlineAction, developerLocationFixture, checkHistoryAction, troubleshootAction, batterySaverAction,
                    explicitReview && id == "smart_engine", explicitReview && id == "local_network_access")
            }
            val entries = rows.toMap()
            require(entries.size == rows.size)
            val visiting = mutableSetOf<String>()
            val visited = mutableSetOf<String>()
            fun visit(id: String) {
                if (id in visited) return
                require(visiting.add(id))
                val entry = entries.getValue(id)
                require(entry.conflicts.all { it != id && id in entries.getValue(it).conflicts })
                require(entry.dependencies.none(entry.conflicts::contains))
                entry.dependencies.forEach(::visit)
                visiting.remove(id)
                visited.add(id)
            }
            entries.keys.forEach(::visit)
            return AndroidModuleCatalogPolicy514(entries)
        }
    }
}
