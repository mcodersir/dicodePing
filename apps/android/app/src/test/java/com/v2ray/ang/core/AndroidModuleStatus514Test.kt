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

    @Test fun malformedWireCannotIntroduceArbitraryStatesOrCounters() {
        val wire = AndroidModuleStatus514.encode(AndroidModuleLifecycle514 { 0L }.snapshot())
        val changes = listOf(
            wire + "junk", wire.replace("Disabled", "UNKNOWN"), wire.replace("ad_block", "raw.profile"),
            wire.replace("0,0,0,0,-1", "101,0,0,0,-1"), wire.replace("0,0,0,0,-1", "0,0,0,0,9000"),
            wire.replace("0,0,0,0,-1", "100,100,0,0,-1"), "A".repeat(900),
        )
        for (tampered in changes) assertNull(AndroidModuleStatus514.decode(tampered))
    }

    @Test fun clientsAcceptOnlyCanonicalNonce() {
        val id = UUID.randomUUID().toString()
        assertTrue(AndroidModuleStatus514.nonce(id))
        assertFalse(AndroidModuleStatus514.nonce(id + "x"))
        assertFalse(AndroidModuleStatus514.nonce("0-0-0-0-0"))
    }

    private companion object { const val port = 17_654 }
}
