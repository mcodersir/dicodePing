package com.v2ray.ang.ui.shortcuts

/** A previous Android RESULT_OK is not a substitute for rechecking consent before dispatch. */
internal object ShortcutLaunchGate {
    fun acceptedConsent(approved: Boolean, current: Boolean): Boolean = approved && current

    fun canDispatch(foreground: Boolean, current: Boolean, rootMode: Boolean, needsConsent: () -> Boolean): Boolean =
        foreground && current && !rootMode && !needsConsent()
}
