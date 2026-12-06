package com.v2ray.ang.core

import com.v2ray.ang.service.AppliedVpnSplitTunnel
import com.v2ray.ang.service.VpnSplitMode
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.util.UUID

class AndroidModuleStatus514Test {
    @Test fun realSnapshotsRoundtripWithoutRouteOrGenerationMetadata() {
        val x = AndroidModuleLifecycle514 { 0L }
        x.begin("test-private-route-reference")
        x.configure("test-private-route-reference", AndroidModuleLifecycle514.Evidence(
            AndroidManagedModules.Scope(0L, AndroidManagedModules.Mode.Vpn, AndroidManagedModules.PathKind.GeneratedXray, true),
            AndroidManagedModules.Values(ads = true),
        ), port)
        x.ready("test-private-route-reference")
        val response = AndroidModuleStatus514.encode(x.snapshot())
        assertFalse("test-private-route-reference" in response)
        assertFalse(port.toString() in response)
        assertEquals(x.snapshot(), AndroidModuleStatus514.decode(response))
    }

    @Test fun malformedWireCannotIntroduceArbitraryStatesOrMeasurements() {
        val x = AndroidModuleLifecycle514 { 0L }.snapshot()
        val checks = listOf(
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Passed, 37L),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Failed),
        )
        val snapshot = x.copy(recentChecks = checks, newestIsCurrent = true)
        val wire = AndroidModuleStatus514.encode(snapshot)
        assertEquals(snapshot, AndroidModuleStatus514.decode(wire))
        val legacy = wire.replace("DMR3", "DMR2").replace("\n3,1\n", "\n3\n")
        assertEquals(snapshot.copy(newestIsCurrent = false), AndroidModuleStatus514.decode(legacy))
        val changes = listOf(
            wire + "junk", wire.replace("Disabled", "UNKNOWN"), wire.replace("ad_block", "raw.profile"),
            wire.replace("DMR3", "DMR1"), wire.replace("DMR3", "DMR2"), wire.replace("Passed,37", "Passed"),
            wire.replace("Passed,37", "Passed,0"), wire.replace("Passed,37", "Passed,-1"),
            wire.replace("Passed,37", "Passed,+37"), wire.replace("Passed,37", "Passed,9000"),
            wire.replace("NoResult", "NoResult,420"), wire.replace("Failed", "Failed,37"),
            wire.replace("NoResult", "Throttled"), wire.replace("NoResult", "Superseded"),
            wire.replace("\n3,1\n", "\n4,1\n"), wire.replace("\n3,1\n", "\n03,1\n"),
            wire.replace("\n3,1\n", "\n3,2\n"), wire.substringBefore("\n3,1\n") + "\n0,1",
            wire.substringBefore("\n3,1\n") + "\n7,1" + "\nPassed,37".repeat(7), "A".repeat(900),
        )
        for (tampered in changes) assertNull(AndroidModuleStatus514.decode(tampered), tampered)
        assertThrows(IllegalArgumentException::class.java) {
            AndroidModuleStatus514.encode(x.copy(recentChecks = List(7) { checks[0] }))
        }
    }

    @Test fun splitReceiptRequiresReadyCurrentSessionAndIsAbsentAfterFailureOrStop() {
        val life = AndroidModuleLifecycle514 { 0L }
        val receipt = AppliedVpnSplitTunnel(VpnSplitMode.AllowSelected, 3, 1)
        var reads = 0
        fun snapshot() = life.snapshot(includeHistory = false) { reads++; receipt }
        assertNull(snapshot().splitTunnel)
        life.begin("first-session")
        assertNull(snapshot().splitTunnel)
        assertEquals(0, reads)
        life.ready("first-session")
        assertEquals(receipt, snapshot().splitTunnel)
        assertEquals(1, reads)
        life.begin("replacement-during-reload")
        assertNull(snapshot().splitTunnel)
        life.ready("replacement-during-reload")
        assertEquals(receipt, snapshot().splitTunnel)
        life.launchFailed("replacement-during-reload")
        assertNull(snapshot().splitTunnel)
        life.invalidate()
        assertNull(snapshot().splitTunnel)
        assertEquals(2, reads)
    }

    @Test fun splitWireAcceptsOnlyModeAndBoundedCountsAndLegacyIsUnknown() {
        val x = AndroidModuleLifecycle514 { 0L }.snapshot()
        val withSplit = x.copy(splitTunnel = AppliedVpnSplitTunnel(VpnSplitMode.AllowSelected, 3, 1))
        val wire = AndroidModuleStatus514.encode(withSplit)
        assertEquals(withSplit, AndroidModuleStatus514.decode(wire))
        assertEquals(x, AndroidModuleStatus514.decode(AndroidModuleStatus514.encode(x)))
        assertTrue(wire.endsWith("0,0,AllowSelected,3,1"))
        assertNull(AndroidModuleStatus514.decode(wire.replace("DMR4", "DMR3")))
        for ((payload, reason) in listOf(
            "AllowSelected,0,1" to "no applied apps",
            "BypassSelected,3,1" to "unavailable bypass exclusion",
            "Disabled,3,1" to "disabled",
            "AllowSelected,50000,1" to "count overflow",
            "AllowSelected,03,1" to "noncanonical count",
            "AllowSelected,3,-1" to "negative",
            "AllowSelected,3,1,private.package" to "unexpected package",
            "Development,3,1" to "unknown mode",
        )) assertNull(AndroidModuleStatus514.decode(wire.replace("AllowSelected,3,1", payload)), reason)
    }

    @Test fun clientsAcceptOnlyCanonicalNonce() {
        val id = UUID.randomUUID().toString()
        assertTrue(AndroidModuleStatus514.nonce(id))
        assertFalse(AndroidModuleStatus514.nonce(id + "x"))
        assertFalse(AndroidModuleStatus514.nonce("0-0-0-0-0"))
    }

    private companion object { const val port = 17_654 }
}
