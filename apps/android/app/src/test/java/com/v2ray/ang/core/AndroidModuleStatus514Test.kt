package com.v2ray.ang.core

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

    @Test fun clientsAcceptOnlyCanonicalNonce() {
        val id = UUID.randomUUID().toString()
        assertTrue(AndroidModuleStatus514.nonce(id))
        assertFalse(AndroidModuleStatus514.nonce(id + "x"))
        assertFalse(AndroidModuleStatus514.nonce("0-0-0-0-0"))
    }

    private companion object { const val port = 17_654 }
}
