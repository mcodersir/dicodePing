package com.v2ray.ang.ui.modules

import androidx.annotation.StringRes
import com.v2ray.ang.R
import com.v2ray.ang.core.AndroidModuleLifecycle514.Reason

internal enum class AndroidModuleRuntimeCopy514(@StringRes val resource: Int) {
    Measuring(R.string.module_runtime_measuring),
    Active(R.string.module_runtime_active),
    Mandatory(R.string.module_runtime_mandatory),
    UnavailableRoute(R.string.module_runtime_unavailable),
    UnavailableMode(R.string.module_runtime_mode_unavailable),
    Disabled(R.string.module_runtime_disabled),
    WaitingForCore(R.string.module_runtime_waiting),
    WaitingForOptIn(R.string.module_runtime_check_waiting_for_opt_in),
    NextConnection(R.string.module_runtime_waiting_next_connection),
    UsableResponse(R.string.module_runtime_verified),
    NoUsableResponse(R.string.module_runtime_check_no_result),
    FailedToLaunch(R.string.module_runtime_failed),
    Cancelled(R.string.module_runtime_check_cancelled),
    Throttled(R.string.module_runtime_check_throttled),
    DomainRuleNotIncluded(R.string.module_runtime_domain_rule_not_included),
    PowerSaver(R.string.module_runtime_check_power_saver),
}

/** Map only daemon evidence. Never infer the current check from previous entries in history. */
internal fun androidModuleRuntimeCopy514(reason: Reason, moduleId: String): AndroidModuleRuntimeCopy514 = when (reason) {
    Reason.Activated -> if (moduleId == "connection_route_check")
        AndroidModuleRuntimeCopy514.Measuring else AndroidModuleRuntimeCopy514.Active
    Reason.MandatoryRule -> AndroidModuleRuntimeCopy514.Mandatory
    Reason.RouteUnavailable -> AndroidModuleRuntimeCopy514.UnavailableRoute
    Reason.ModeUnavailable -> AndroidModuleRuntimeCopy514.UnavailableMode
    Reason.NotRequested -> AndroidModuleRuntimeCopy514.Disabled
    Reason.AwaitingCore -> AndroidModuleRuntimeCopy514.WaitingForCore
    Reason.AwaitingOptIn -> AndroidModuleRuntimeCopy514.WaitingForOptIn
    Reason.NextConnection -> AndroidModuleRuntimeCopy514.NextConnection
    Reason.Verified -> AndroidModuleRuntimeCopy514.UsableResponse
    Reason.ProbeFailed -> AndroidModuleRuntimeCopy514.NoUsableResponse
    Reason.LaunchFailed -> AndroidModuleRuntimeCopy514.FailedToLaunch
    Reason.Superseded -> AndroidModuleRuntimeCopy514.Cancelled
    Reason.Throttled -> AndroidModuleRuntimeCopy514.Throttled
    Reason.DomainRuleNotIncluded -> AndroidModuleRuntimeCopy514.DomainRuleNotIncluded
    Reason.PowerSaver -> AndroidModuleRuntimeCopy514.PowerSaver
}
