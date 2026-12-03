package com.v2ray.ang.ui.shortcuts

internal object ShortcutRouteChoice {
    /** Do not choose an arbitrary account when several verified accounts are available. */
    fun fox(lastUsed: String?, selected: String?, candidates: List<String>): String? {
        val safe = candidates.filter { it.isNotBlank() }.distinct()
        return lastUsed?.takeIf(safe::contains)
            ?: selected?.takeIf(safe::contains)
            ?: safe.singleOrNull()
    }

    /** The selected profile is not a substitute for one that actually started. */
    fun lastSuccessful(lastUsed: String?, canUse: (String) -> Boolean): String? =
        lastUsed?.takeIf { it.isNotBlank() && canUse(it) }
}
