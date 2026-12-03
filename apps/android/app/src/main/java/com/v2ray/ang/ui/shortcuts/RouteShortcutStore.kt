package com.v2ray.ang.ui.shortcuts

import android.content.Context
import com.v2ray.ang.core.FoxAccounts
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.enums.EConfigType

internal object RouteShortcutStore {
    private const val LAST = "dicode_shortcuts_last_successful_route"
    private const val LAST_FOX = "dicode_shortcuts_last_successful_fox"

    /** Called only by the daemon once the route is ready, not when it is merely selected. */
    fun recordReady(guid: String) {
        if (guid.isBlank()) return
        val node = MmkvManager.decodeServerConfig(guid) ?: return
        if (!LauncherManager.hasUsableServer(node)) return
        MmkvManager.encodeSettings(LAST, guid)
        if (runCatching { managedFoxAccountId(guid) }.getOrNull() != null) MmkvManager.encodeSettings(LAST_FOX, guid)
    }

    fun resolve(context: Context, kind: RouteShortcutKind): String? {
        val verified by lazy { FoxAccounts.list(context).filterNot { it.pending }.map { it.id }.toSet() }
        fun usable(guid: String): Boolean {
            val node = MmkvManager.decodeServerConfig(guid) ?: return false
            if (!LauncherManager.hasUsableServer(node)) return false
            return runCatching {
                val foxId = managedFoxAccountId(guid)
                    ?: FoxAccounts.resolveProfile(context, node)?.accountId
                val looksLikeImportedFox = node.configType == EConfigType.SOCKS &&
                    node.server == "127.0.0.1" && node.serverPort == FoxAccounts.LOCAL_PORT.toString()
                if (foxId != null) foxId in verified else !looksLikeImportedFox
            }.getOrDefault(false)
        }
        if (kind == RouteShortcutKind.LastSuccessful)
            return ShortcutRouteChoice.lastSuccessful(MmkvManager.decodeSettingsString(LAST), ::usable)

        val candidates = MmkvManager.decodeSubscriptions().asSequence()
            .filter { it.subscription.url.removePrefix("dicode-fox://") in verified &&
                it.subscription.url.startsWith("dicode-fox://") }
            .flatMap { MmkvManager.decodeServerList(it.guid).asSequence() }
            .filter { usable(it) && managedFoxAccountId(it) in verified }
            .toList()
        return ShortcutRouteChoice.fox(
            MmkvManager.decodeSettingsString(LAST_FOX),
            MmkvManager.getSelectServer(),
            candidates,
        )
    }

    private fun managedFoxAccountId(guid: String): String? =
        FoxAccounts.profile(MmkvManager.decodeServerConfig(guid))?.accountId
            ?: MmkvManager.decodeServerRaw(guid)?.let { FoxAccounts.profile(it) }?.accountId
}
