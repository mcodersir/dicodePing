package com.v2ray.ang.dto

import com.v2ray.ang.core.AetherCore
import com.v2ray.ang.core.AndroidModuleLifecycle514
import com.v2ray.ang.core.AndroidSmartRoutePolicy

data class ConfigResult(
    var status: Boolean,
    var guid: String? = null,
    var content: String = "",
    var errorMessage: String = "",
    /** True when [errorMessage] is a localized resource string meant for the screen. */
    var localizedError: Boolean = false,
    /** The Aether core the configuration runs on, when it has an Aether outbound; the daemon starts it. */
    var aetherCore: AetherCore? = null,
    var foxAccountId: String? = null,
    var foxCountry: String = "REC",
    var foxPort: Int = 0,
    var foxUpstreamSocksPort: Int = 0,
    var singBoxConfig: String? = null,
    var singBoxPort: Int = 0,
) {
    /** Daemon-only launch attestations; never part of imported or exported config. */
    @Transient internal var moduleRuntimeEvidence: AndroidModuleLifecycle514.Evidence? = null
    @Transient internal var smartRuntime: AndroidSmartRoutePolicy.Runtime? = null
}
