package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Mode
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Outcome
import com.v2ray.ang.core.AndroidManagedModules.PathKind
import com.v2ray.ang.core.AndroidManagedModules.Scope
import com.v2ray.ang.core.AndroidManagedModules.Snapshot
import com.v2ray.ang.core.AndroidManagedModules.Values
import com.v2ray.ang.core.AndroidSmartEnginePlanner as Planner
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Effective
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Profile
import com.v2ray.ang.core.AndroidSmartEnginePlanner.Timing
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class AndroidSmartEnginePlannerTest {
    private val vpn = Scope(7, Mode.Vpn, PathKind.GeneratedXray, blockRouteAvailable = true, diagnosticPathAvailable = true)
    private val manual = Snapshot(5, Values(udp443 = true))

    @Test fun profilesOfferOnlyExplicitChangesAndNeverTouchManualUdp443() {
        val expected = mapOf(
            Profile.Performance to emptySet(),
            Profile.Balanced to setOf(Module.Ads, Module.PostConnectCheck),
            Profile.Security to setOf(Module.Ads, Module.Trackers, Module.PostConnectCheck),
            Profile.Stability to setOf(Module.PostConnectCheck),
            Profile.Custom to emptySet(),
        )
        expected.forEach { (profile, changes) ->
            val proposal = Planner.preview(profile, manual, vpn)
            assertEquals(changes, proposal.rows.filter { it.eligibleChange != null }.map { it.module }.toSet())
            assertEquals(Module.entries.toSet(), proposal.rows.map { it.module }.toSet())
            val udp = proposal.rows.single { it.module == Module.Udp443 }
            assertEquals(true, udp.saved)
            assertNull(udp.requested)
            assertNull(udp.eligibleChange)
            assertFalse(proposal.reconnectAutomatically)
            assertTrue(proposal.rows.all { it.effective == Effective.NotObserved })
        }
    }

    @Test fun performanceOnlyDisablesOptionalCheckAfterAQualifiedReadyEvent() {
        val before = Snapshot(9, Values(ads = true, trackers = true, udp443 = true, postConnectCheck = true))
        val ok = Planner.preview(Profile.Performance, before, vpn)
        val change = ok.rows.single { it.eligibleChange != null }
        assertEquals(Module.PostConnectCheck, change.module)
        assertEquals(false, change.requested)
        assertEquals(false, change.eligibleChange)
        assertEquals(Timing.NextReadyEvent, change.timing)
        assertFalse(ok.requiresNewConnectionToTakeEffect)
        val blocked = Planner.preview(Profile.Performance, before, vpn.copy(diagnosticPathAvailable = false))
        assertTrue(blocked.rows.all { it.eligibleChange == null })
    }

    @Test fun generatedRulesAndIndependentDiagnosticHaveDifferentTiming() {
        val proposal = Planner.preview(Profile.Security, manual, vpn)
        assertTrue(proposal.requiresNewConnectionToTakeEffect)
        assertEquals(Timing.NextGeneratedConnection, proposal.rows.first { it.module == Module.Ads }.timing)
        assertEquals(Timing.NextReadyEvent, proposal.rows.first { it.module == Module.PostConnectCheck }.timing)
        assertFalse(proposal.reconnectAutomatically)
    }

    @Test fun importedAndChainPathsCannotGetManagedFilters() {
        for (path in listOf(PathKind.ImportedJson, PathKind.ProxyChain)) {
            val proposal = Planner.preview(Profile.Security, manual, vpn.copy(path = path))
            val filters = proposal.rows.filter { it.module != Module.PostConnectCheck }
            assertTrue(filters.all { it.capability == Outcome.ReadOnlyConfiguration && it.eligibleChange == null })
            val check = proposal.rows.single { it.module == Module.PostConnectCheck }
            // An independently qualified diagnostic does not write or modify imported JSON.
            assertEquals(Timing.NextReadyEvent, check.timing)
            assertFalse(proposal.requiresNewConnectionToTakeEffect)
        }
    }

    @Test fun missingRouteOrStoreNeverPretendsToOfferChanges() {
        for (scope in listOf(null, vpn.copy(mode = Mode.Unknown), vpn.copy(generation = -1))) {
            val unknown = Planner.preview(Profile.Security, manual, scope)
            assertNull(unknown.reviewedScope)
            assertTrue(unknown.rows.all { it.capability == null && it.eligibleChange == null && it.timing == Timing.None })
            assertEquals(true, unknown.rows.first { it.module == Module.Ads }.requested)
        }
        val unavailable = Planner.preview(Profile.Security, null, vpn)
        assertNull(unavailable.baseline)
        assertTrue(unavailable.rows.all { it.saved == null && it.eligibleChange == null })
    }

    @Test fun rootAndMeasurementAreNotQualifiedEvenWithFlagsSet() {
        val root = Planner.preview(Profile.Security, manual, vpn.copy(mode = Mode.Root))
        assertTrue(root.rows.all { it.capability == Outcome.UnsupportedMode && it.eligibleChange == null })
        val measure = Planner.preview(Profile.Security, manual, vpn.copy(path = PathKind.Measurement))
        assertTrue(measure.rows.all { it.capability == Outcome.UnsupportedPath && it.eligibleChange == null })
    }

    @Test fun foxAlreadyBlockedUdpAndCustomChoicesRemainUndisturbed() {
        val fox = vpn.copy(mode = Mode.ProxyOnly, path = PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true)
        val proposal = Planner.preview(Profile.Custom, manual, fox)
        val udp = proposal.rows.single { it.module == Module.Udp443 }
        assertEquals(Outcome.AlreadyEnforced, udp.capability)
        assertEquals(true, udp.saved)
        assertTrue(proposal.rows.all { it.requested == null && it.eligibleChange == null })
        val noBlock = Planner.preview(Profile.Security, manual, fox.copy(blockRouteAvailable = false))
        assertEquals(Outcome.BlockRouteUnavailable, noBlock.rows.single { it.module == Module.Ads }.capability)
        assertTrue(noBlock.rows.filter { it.module != Module.PostConnectCheck }.all { it.eligibleChange == null })
    }
}
