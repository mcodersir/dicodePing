package com.v2ray.ang.ui.modules

import com.v2ray.ang.core.AndroidModuleLifecycle514.Phase
import com.v2ray.ang.core.AndroidModuleLifecycle514.Reason
import com.v2ray.ang.core.AndroidModuleStatus514

/** Interprets an already-verified live daemon snapshot; never reads an OS setting or starts a check. */
internal enum class AndroidBatterySaverReceipt514 {
    NoLiveReceipt, NoSkipReported, OptionalCheckSkipped;

    companion object {
        fun from(snapshot: AndroidModuleStatus514.Snapshot?): AndroidBatterySaverReceipt514 {
            val check = snapshot?.states?.singleOrNull { it.moduleId == "connection_route_check" }
                ?: return NoLiveReceipt
            if (check.reason == Reason.AwaitingCore || check.reason == Reason.LaunchFailed) return NoLiveReceipt
            return if (check.reason == Reason.PowerSaver && check.phase == Phase.Finished &&
                !check.effective && check.desired == true
            ) OptionalCheckSkipped else NoSkipReported
        }
    }
}
