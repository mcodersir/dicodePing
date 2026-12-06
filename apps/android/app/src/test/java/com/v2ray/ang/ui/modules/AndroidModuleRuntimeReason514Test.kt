package com.v2ray.ang.ui.modules

import com.v2ray.ang.core.AndroidModuleLifecycle514.Reason
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class AndroidModuleRuntimeReason514Test {
    @Test fun optionalCheckDisambiguatesDaemonStatusesWithoutUsingHistory() {
        val expected = mapOf(
            Reason.Activated to AndroidModuleRuntimeCopy514.Measuring,
            Reason.MandatoryRule to AndroidModuleRuntimeCopy514.Mandatory,
            Reason.RouteUnavailable to AndroidModuleRuntimeCopy514.UnavailableRoute,
            Reason.ModeUnavailable to AndroidModuleRuntimeCopy514.UnavailableMode,
            Reason.NotRequested to AndroidModuleRuntimeCopy514.Disabled,
            Reason.AwaitingCore to AndroidModuleRuntimeCopy514.WaitingForCore,
            Reason.AwaitingOptIn to AndroidModuleRuntimeCopy514.WaitingForOptIn,
            Reason.NextConnection to AndroidModuleRuntimeCopy514.NextConnection,
            Reason.Verified to AndroidModuleRuntimeCopy514.UsableResponse,
            Reason.ProbeFailed to AndroidModuleRuntimeCopy514.NoUsableResponse,
            Reason.LaunchFailed to AndroidModuleRuntimeCopy514.FailedToLaunch,
            Reason.Superseded to AndroidModuleRuntimeCopy514.Cancelled,
            Reason.Throttled to AndroidModuleRuntimeCopy514.Throttled,
            Reason.DomainRuleNotIncluded to AndroidModuleRuntimeCopy514.DomainRuleNotIncluded,
            Reason.PowerSaver to AndroidModuleRuntimeCopy514.PowerSaver,
        )
        val resolved = Reason.entries.associateWith { androidModuleRuntimeCopy514(it, "connection_route_check") }
        assertEquals(expected, resolved)
        assertEquals(resolved.size, resolved.values.toSet().size)
        assertEquals(AndroidModuleRuntimeCopy514.Active, androidModuleRuntimeCopy514(Reason.Activated, "ad_block"))
    }
}
