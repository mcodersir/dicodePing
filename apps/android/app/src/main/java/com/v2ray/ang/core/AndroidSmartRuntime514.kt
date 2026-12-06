package com.v2ray.ang.core

import android.content.Context
import com.v2ray.ang.AppConfig
import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.core.AndroidSmartRoutePolicy.Binding
import com.v2ray.ang.core.AndroidSmartRoutePolicy.RemovalReview
import com.v2ray.ang.core.AndroidSmartRoutePolicy.Review
import com.v2ray.ang.core.AndroidSmartRoutePolicy.Runtime
import com.v2ray.ang.core.AndroidSmartRoutePolicy.Saved
import com.v2ray.ang.core.AndroidSmartRoutePolicy.Version
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.util.JsonUtil

internal object AndroidSmartRuntime514 {
    enum class Reason { NoSelection, UnknownSelection, UnsupportedMode, Imported, Complex, AdditionalCore, InvalidGraph, NoBlockRoute, Storage, Stale }
    sealed interface State {
        data class Ready(val binding: Binding, val version: Version) : State {
            fun review(profile: Profile) = Review(binding, version, profile)
            fun reviewRemoval() = AndroidSmartRoutePolicy.reviewRemoval(binding, version)
        }
        data class Unavailable(val reason: Reason) : State
    }

    fun mode(): Mode {
        if (SettingsManager.isRootMode()) return Mode.Root
        return when (MmkvManager.decodeSettingsString(AppConfig.PREF_MODE)) {
            null, AppConfig.VPN -> Mode.Vpn
            // This is the only explicit non-VPN mode value in Settings.
            "Proxy only" -> Mode.ProxyOnly
            else -> Mode.Unknown
        }
    }

    private fun current(base: ModulePreferenceRecord, reviewGraph: ((String, ProfileItem, Mode) -> Reason?)? = null): State {
        val selected = MmkvManager.getSelectServer()?.takeIf(String::isNotBlank)
            ?: return State.Unavailable(Reason.NoSelection)
        val session = LauncherManager.connectionRequestVersion()
        val mode = mode()
        val profile = MmkvManager.decodeServerConfig(selected) ?: return State.Unavailable(Reason.UnknownSelection)
        val inspectedRoute = if (reviewGraph != null) routeStamp(selected, profile, mode) else null
        val reason = try {
            reviewGraph?.invoke(selected, profile, mode)
        } catch (_: IllegalArgumentException) {
            Reason.InvalidGraph
        } catch (_: IllegalStateException) {
            Reason.InvalidGraph
        }
        reason?.let { return State.Unavailable(it) }
        val route = routeStamp(selected, profile, mode)
        if ((inspectedRoute != null && inspectedRoute != route) || MmkvManager.getSelectServer() != selected ||
            LauncherManager.connectionRequestVersion() != session || mode() != mode ||
            MmkvManager.decodeServerConfig(selected) != profile) return State.Unavailable(Reason.Stale)
        return State.Ready(Binding(route, base, session), Version())
    }

    fun read(context: Context): State {
        // Resolve chains and named routing targets before taking the shared module/restore gate.
        // Under the gate only short individual MMKV reads remain (never withProfileIndexLock).
        val snapshot = MmkvManager.readModulePreferences(300) ?: return State.Unavailable(Reason.Storage)
        val inspected = current(snapshot) { guid, profile, mode ->
            CoreConfigManager.reviewSmartRoute(context, guid, profile, mode)
        }
        if (inspected !is State.Ready) return inspected
        return MmkvManager.withSmartRoutePreferences { base, store ->
            val before = base() ?: return@withSmartRoutePreferences State.Unavailable(Reason.Storage)
            if ((current(before) as? State.Ready)?.binding != inspected.binding) {
                return@withSmartRoutePreferences State.Unavailable(Reason.Stale)
            }
            val version = store.read() ?: return@withSmartRoutePreferences State.Unavailable(Reason.Storage)
            inspected.copy(version = version)
        } ?: State.Unavailable(Reason.Storage)
    }

    fun apply(context: Context, review: Review, checkpoint: () -> Unit): Saved? {
        checkpoint()
        val inspected = read(context) as? State.Ready ?: return null
        if (inspected.binding != review.binding || inspected.version != review.previous) return null
        return MmkvManager.withSmartRoutePreferences { base, store ->
            fun binding() = base()?.let { (current(it) as? State.Ready)?.binding }
            val before = store.read() ?: return@withSmartRoutePreferences null
            val choice = AndroidSmartRoutePolicy.decide(review, binding(), before) ?: return@withSmartRoutePreferences null
            val committed = store.replace(before, choice) {
                checkpoint()
                binding() == review.binding
            } ?: return@withSmartRoutePreferences null
            Saved(before, committed, review.binding)
        }
    }

    fun remove(context: Context, review: RemovalReview, checkpoint: () -> Unit): Boolean {
        checkpoint()
        val inspected = read(context) as? State.Ready ?: return false
        if (!AndroidSmartRoutePolicy.canRemove(review, inspected.binding, inspected.version)) return false
        return MmkvManager.withSmartRoutePreferences { base, store ->
            fun binding() = base()?.let { (current(it) as? State.Ready)?.binding }
            val before = store.read() ?: return@withSmartRoutePreferences false
            if (!AndroidSmartRoutePolicy.canRemove(review, binding(), before)) return@withSmartRoutePreferences false
            store.replace(before, null) {
                checkpoint()
                binding() == review.binding
            } != null
        } == true
    }

    fun undo(saved: Saved, checkpoint: () -> Unit): Boolean =
        MmkvManager.withSmartRoutePreferences { base, store ->
            store.replace(saved.committed, saved.previous.choice) {
                checkpoint()
                val snapshot = base() ?: return@replace false
                (current(snapshot) as? State.Ready)?.binding == saved.binding
            } != null
        } == true

    private fun diagnosticPotential() = SettingsManager.isLocalProxyKept() &&
        !MmkvManager.decodeSettingsBool(AppConfig.PREF_PROXY_SHARING) &&
        (SettingsManager.getSocksUsername() == null || SettingsManager.getSocksPassword() == null)

    internal fun routeStamp(guid: String, profile: ProfileItem, mode: Mode) =
        AndroidSmartRoutePolicy.Route(mode, AndroidSmartRoutePolicy.digest("ordinary-xray-v1", guid, mode.name,
            SettingsManager.isUsingHevTun().toString(), JsonUtil.toJson(profile),
            JsonUtil.toJson(MmkvManager.decodeRoutingRulesets())), diagnosticPotential())

    /** Only the daemon with a built ordinary graph and real mode may consume an overlay. */
    fun admit(
        guid: String, profile: ProfileItem, actualMode: Mode, baseline: ModulePreferenceRecord,
        isOrdinaryGraph: Boolean, hasBlockRoute: Boolean, diagnosticBuilt: Boolean,
        previous: Runtime?, reusePrevious: Boolean, request: String, generationStamp: AndroidSmartRoutePolicy.Route,
    ): Runtime? {
        // Ordinary app export and speed tests never call this method.
        if (!isOrdinaryGraph || !hasBlockRoute || actualMode != mode() || !LauncherManager.isConnectionRequestCurrent(request) ||
            MmkvManager.getSelectServer() != guid || MmkvManager.decodeServerConfig(guid) != profile) return null
        val route = routeStamp(guid, profile, actualMode)
        if (route != generationStamp || route.diagnosticAvailable != diagnosticBuilt) return null
        val binding = Binding(route, baseline, request)
        if (reusePrevious) return previous?.takeIf { it.binding == binding }
        return MmkvManager.withSmartRoutePreferences { base, store ->
            if (base() != baseline || LauncherManager.connectionRequestVersion() != binding.session ||
                MmkvManager.getSelectServer() != guid || MmkvManager.decodeServerConfig(guid) != profile ||
                mode() != actualMode || routeStamp(guid, profile, actualMode) != route) return@withSmartRoutePreferences null
            val version = store.read() ?: return@withSmartRoutePreferences null
            AndroidSmartRoutePolicy.active(version, binding, isOrdinaryGraph, hasBlockRoute)
        }
    }

    fun optionalCheckEnabled(runtime: Runtime?): Boolean {
        if (runtime == null) return MmkvManager.readModulePreferences(300)?.values?.postConnectCheck == true
        // A Smart or manual settings change during this session may revoke permission,
        // never authorizing new optional work against an old ready event.
        return MmkvManager.withSmartRoutePreferences { base, store ->
            val snapshot = base() ?: return@withSmartRoutePreferences false
            if (snapshot != runtime.binding.base || !LauncherManager.isConnectionRequestCurrent(runtime.binding.session)) {
                return@withSmartRoutePreferences false
            }
            val guid = MmkvManager.getSelectServer() ?: return@withSmartRoutePreferences false
            val profile = MmkvManager.decodeServerConfig(guid) ?: return@withSmartRoutePreferences false
            if (routeStamp(guid, profile, mode()) != runtime.binding.route) return@withSmartRoutePreferences false
            val current = store.read() ?: return@withSmartRoutePreferences false
            if (!runtime.values.postConnectCheck) return@withSmartRoutePreferences false
            current.choice == runtime.choice
        } == true
    }
}
