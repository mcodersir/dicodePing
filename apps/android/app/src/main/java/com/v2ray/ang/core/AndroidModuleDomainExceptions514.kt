package com.v2ray.ang.core

import android.content.Context
import com.v2ray.ang.handler.MmkvManager

/** The inspected route and versions are compared again under the existing writer/restore gate. */
internal object AndroidModuleDomainExceptions514 {
    data class Review(
        val saved: ModuleDomainExceptions514.Revision,
        val binding: AndroidSmartRoutePolicy.Binding,
    )
    sealed interface State {
        data class Ready(val review: Review) : State
        data class Unavailable(val reason: AndroidSmartRuntime514.Reason) : State
    }

    private fun binding(
        base: ModulePreferenceRecord,
        inspect: ((String, com.v2ray.ang.dto.entities.ProfileItem, AndroidManagedModules.Mode) -> AndroidSmartRuntime514.Reason?)? = null,
    ): AndroidSmartRoutePolicy.Binding? {
        val guid = MmkvManager.getSelectServer()?.takeIf(String::isNotBlank) ?: return null
        val mode = AndroidSmartRuntime514.mode()
        val session = LauncherManager.connectionRequestVersion()
        val profile = MmkvManager.decodeServerConfig(guid) ?: return null
        val route = AndroidSmartRuntime514.routeStamp(guid, profile, mode)
        if (inspect?.invoke(guid, profile, mode) != null) return null
        if (guid != MmkvManager.getSelectServer() || mode != AndroidSmartRuntime514.mode() ||
            session != LauncherManager.connectionRequestVersion() || profile != MmkvManager.decodeServerConfig(guid) ||
            route != AndroidSmartRuntime514.routeStamp(guid, profile, mode)) return null
        return AndroidSmartRoutePolicy.Binding(route, base, session)
    }

    fun review(context: Context): State {
        val before = MmkvManager.readModulePreferences(300)
            ?: return State.Unavailable(AndroidSmartRuntime514.Reason.Storage)
        val saved = MmkvManager.readModuleDomainExceptions()
            ?: return State.Unavailable(AndroidSmartRuntime514.Reason.Storage)
        var failure = AndroidSmartRuntime514.Reason.Stale
        val scope = binding(before) { guid, profile, mode ->
            runCatching { CoreConfigManager.reviewSmartRoute(context, guid, profile, mode) }
                .getOrElse { AndroidSmartRuntime514.Reason.InvalidGraph }
                .also { if (it != null) failure = it }
        } ?: return State.Unavailable(failure)
        return if (MmkvManager.readModulePreferences(300) != before || MmkvManager.readModuleDomainExceptions() != saved)
            State.Unavailable(AndroidSmartRuntime514.Reason.Stale)
        else State.Ready(Review(saved, scope))
    }

    fun save(context: Context, review: Review, chosen: ModuleDomainExceptions514.Families,
             beforeCommit: () -> Unit): Boolean {
        beforeCommit()
        if (this.review(context) != State.Ready(review)) return false
        return MmkvManager.updateModuleDomainExceptions(review.saved, chosen, review.binding.base) {
            beforeCommit()
            binding(review.binding.base) == review.binding
        } != null
    }
}
