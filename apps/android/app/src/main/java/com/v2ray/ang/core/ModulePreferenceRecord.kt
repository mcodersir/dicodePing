package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import java.util.UUID

/** Exactly the four app-owned choices; never contains configuration or network data. */
internal data class ModulePreferenceRecord(
    val revision: Long, val values: Values, val token: String, val archiveEpoch: String = "",
) {
    fun encode(): String = "1:$revision:$token:" + Module.entries.joinToString("") {
        if (values.get(it)) "1" else "0"
    }

    fun next(changes: Map<Module, Boolean>): ModulePreferenceRecord? {
        var next = values
        changes.forEach { (module, enabled) -> next = next.with(module, enabled) }
        if (next == values) return this
        if (revision == Long.MAX_VALUE) return null
        return ModulePreferenceRecord(revision + 1, next, UUID.randomUUID().toString(), archiveEpoch)
    }

    companion object {
        const val KEY = "dicode_module_preferences_v1"
        private val schema = Regex("1:([1-9][0-9]{0,18}):([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}):([01]{4})")

        fun legacy(values: Values) = ModulePreferenceRecord(0, values, "")
        fun decode(encoded: String): ModulePreferenceRecord? {
            if (encoded.length !in 45..63) return null
            val match = schema.matchEntire(encoded) ?: return null
            val (_, revText, token, bits) = match.groupValues
            val revision = revText.toLongOrNull() ?: return null
            return ModulePreferenceRecord(revision, Values(bits[0] == '1', bits[1] == '1', bits[2] == '1', bits[3] == '1'), token)
        }

        fun moduleForKey(key: String): Module? = when (key) {
            ConnectionAdBlock.SETTING -> Module.Ads
            ConnectionAdBlock.TRACKERS_SETTING -> Module.Trackers
            ConnectionAdBlock.UDP443_SETTING -> Module.Udp443
            AndroidManagedModules.LEGACY_DIAGNOSTIC_KEY -> Module.PostConnectCheck
            else -> null
        }
    }
}

/** A failed read is never equivalent to valid settings with all switches off. */
internal sealed interface ModuleLaunchAdmission {
    data object Excluded : ModuleLaunchAdmission
    data object Unavailable : ModuleLaunchAdmission
    data class Ready(val record: ModulePreferenceRecord) : ModuleLaunchAdmission {
        val snapshot = AndroidManagedModules.Snapshot(record.revision, record.values)
    }

    companion object {
        fun prepare(appOwned: Boolean, read: () -> ModulePreferenceRecord?): ModuleLaunchAdmission {
            if (!appOwned) return Excluded
            val record = read() ?: return Unavailable
            return Ready(record)
        }
    }
}
