package com.v2ray.ang.ui.modules

import com.v2ray.ang.core.AndroidManagedModules
import com.v2ray.ang.core.AndroidModuleLifecycle514
import com.v2ray.ang.core.AndroidModuleStatus514
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class AndroidBatterySaverReceipt514Test {
    private val vpn = AndroidManagedModules.Scope(0L, AndroidManagedModules.Mode.Vpn,
        AndroidManagedModules.PathKind.GeneratedXray, blockRouteAvailable = true)
    private val evidence = AndroidModuleLifecycle514.Evidence(vpn,
        AndroidManagedModules.Values(ads = true, postConnectCheck = true))

    @Test fun skipReceiptFollowsOnlyTheCurrentDaemonGenerationAndIsNotRetried() {
        val life = AndroidModuleLifecycle514 { 0L }
        assertEquals(AndroidBatterySaverReceipt514.NoLiveReceipt, AndroidBatterySaverReceipt514.from(null))
        life.begin("first")
        life.configure("first", evidence, 10808)
        assertTrue(life.ready("first"))
        val ticket = requireNotNull(life.claim("first"))
        assertNull(life.start(ticket, enabled = true, powerSaver = true))
        val decoded = AndroidModuleStatus514.decode(AndroidModuleStatus514.encode(life.snapshot()))
        assertEquals(AndroidBatterySaverReceipt514.OptionalCheckSkipped, AndroidBatterySaverReceipt514.from(decoded))
        assertTrue(life.states().single { it.moduleId == "ad_block" }.effective)
        assertNull(life.start(ticket, enabled = true, powerSaver = false))
        assertFalse(life.finishMeasurement(ticket, 31, 31))

        life.invalidate("first")
        assertEquals(AndroidBatterySaverReceipt514.NoLiveReceipt, AndroidBatterySaverReceipt514.from(life.snapshot()))
        life.begin("second")
        life.configure("second", evidence, 10808)
        assertTrue(life.ready("second"))
        assertEquals(AndroidBatterySaverReceipt514.NoSkipReported, AndroidBatterySaverReceipt514.from(life.snapshot()))
        assertEquals(10808, life.start(requireNotNull(life.claim("second")), enabled = true, powerSaver = false))
    }

    @Test fun inconsistentStatusDoesNotInventASkip() {
        val life = AndroidModuleLifecycle514 { 0L }
        val clean = life.snapshot()
        val invalid = clean.states.map { row ->
            if (row.moduleId != "connection_route_check") row else row.copy(
                reason = AndroidModuleLifecycle514.Reason.PowerSaver,
                phase = AndroidModuleLifecycle514.Phase.Running,
                effective = true,
                desired = true,
            )
        }
        assertEquals(AndroidBatterySaverReceipt514.NoSkipReported,
            AndroidBatterySaverReceipt514.from(clean.copy(states = invalid)))
    }
}
