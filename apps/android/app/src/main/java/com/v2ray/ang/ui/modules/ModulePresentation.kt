package com.v2ray.ang.ui.modules

import java.text.Normalizer
import java.util.Locale

internal enum class ModuleProfileContext { Unknown, None, Imported, AppManaged, Chain }
internal enum class ModuleRouteNote { Unverified, SelectProfile, ImportReadOnly, ManagedNeedsVerification, ChainNeedsVerification, RootLegacy }

/** These describe the stored selection, never the connected daemon. */
internal fun routeNote(profile: ModuleProfileContext, rootSelected: Boolean): ModuleRouteNote = when {
    profile == ModuleProfileContext.Imported -> ModuleRouteNote.ImportReadOnly
    profile == ModuleProfileContext.None -> ModuleRouteNote.SelectProfile
    rootSelected -> ModuleRouteNote.RootLegacy
    profile == ModuleProfileContext.AppManaged -> ModuleRouteNote.ManagedNeedsVerification
    profile == ModuleProfileContext.Chain -> ModuleRouteNote.ChainNeedsVerification
    else -> ModuleRouteNote.Unverified
}

internal fun moduleMatches(query: String, vararg labels: String): Boolean {
    fun String.normalize(): String = Normalizer.normalize(this, Normalizer.Form.NFKD)
        .lowercase(Locale.ROOT)
        .replace(Regex("\\p{M}+"), "")
        .map { c ->
            when (c) {
                'ي', 'ى' -> 'ی'
                'ك' -> 'ک'
                'ـ', '\u200c', '\u200d' -> ' '
                else -> c.digitToIntOrNull()?.digitToChar() ?: c
            }
        }.joinToString("")
    val words = query.normalize().trim().split(Regex("\\s+")).filter { it.isNotEmpty() }
    val searchable = labels.joinToString(" ").normalize()
    return words.all { it in searchable }
}
