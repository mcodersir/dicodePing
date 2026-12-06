package com.v2ray.ang.core

import android.content.Context
import com.v2ray.ang.handler.MmkvManager

/** Real module-only settings transaction; doesn't contact the daemon or modify the selected profile. */
internal object ModuleSettingsRecovery514 {
    fun review(context: Context, saved: ModuleSettingsCheckpoint514.Saved): ModuleSettingsCheckpoint514.Review? {
        val baseline = MmkvManager.readModulePreferences(300) ?: return null
        val guid = MmkvManager.getSelectServer()?.takeIf(String::isNotBlank) ?: return null
        val mode = AndroidSmartRuntime514.mode()
        val session = LauncherManager.connectionRequestVersion()
        val profile = MmkvManager.decodeServerConfig(guid) ?: return null
        val route = AndroidSmartRuntime514.routeStamp(guid, profile, mode)
        val inspected = runCatching { CoreConfigManager.reviewSmartRoute(context, guid, profile, mode) }
        if (inspected.isFailure || inspected.getOrNull() != null) return null
        val expected = AndroidSmartRoutePolicy.Binding(route, baseline, session)
        if (guid != MmkvManager.getSelectServer() || expected != binding(baseline) ||
            MmkvManager.readModulePreferences(300) != baseline ||
            MmkvManager.readModuleCheckpoint() != ModuleSettingsCheckpoint514.Read.Found(saved)) return null
        return ModuleSettingsCheckpoint514.Review(saved, baseline, expected)
            .takeIf { ModuleSettingsCheckpoint514.plan(it) != null }
    }

    fun restore(context: Context, accepted: ModuleSettingsCheckpoint514.Review, beforeWrite: () -> Unit): ModulePreferenceRecord? {
        beforeWrite()
        // Resolve named graph inputs outside the preference/archive gate.
        val checked = review(context, accepted.saved)
        if (checked != accepted) return null
        return MmkvManager.restoreModuleCheckpoint(accepted, ::binding, beforeWrite)
    }

    private fun binding(record: ModulePreferenceRecord): AndroidSmartRoutePolicy.Binding? {
        val guid = MmkvManager.getSelectServer()?.takeIf(String::isNotBlank) ?: return null
        val mode = AndroidSmartRuntime514.mode()
        val session = LauncherManager.connectionRequestVersion()
        val profile = MmkvManager.decodeServerConfig(guid) ?: return null
        val route = AndroidSmartRuntime514.routeStamp(guid, profile, mode)
        if (guid != MmkvManager.getSelectServer() || mode != AndroidSmartRuntime514.mode() ||
            session != LauncherManager.connectionRequestVersion() || profile != MmkvManager.decodeServerConfig(guid)) return null
        return AndroidSmartRoutePolicy.Binding(route, record, session)
    }
}
