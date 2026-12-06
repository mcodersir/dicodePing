package com.v2ray.ang.core

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

class AndroidModuleLifecycle514Test {
    private val vpn = AndroidManagedModules.Scope(0L, AndroidManagedModules.Mode.Vpn,
        AndroidManagedModules.PathKind.GeneratedXray, blockRouteAvailable = true)
    private fun life(scope: AndroidManagedModules.Scope = vpn, values: AndroidManagedModules.Values = AndroidManagedModules.Values(postConnectCheck = true),
                     port: Int? = 10808, clock: () -> Long = { 0L }): AndroidModuleLifecycle514 =
        AndroidModuleLifecycle514(clock).also { x ->
            x.begin("a")
            x.configure("a", AndroidModuleLifecycle514.Evidence(scope, values), port)
            x.ready("a")
        }

    @Test fun powerSaverSkipsOnlyOptionalWorkWithoutSpendingProbeCooldown() {
        val x = life(values = AndroidManagedModules.Values(ads = true, postConnectCheck = true))
        val skipped = checkNotNull(x.claim("a"))
        assertNull(x.start(skipped, enabled = true, powerSaver = true))
        assertEquals(AndroidModuleLifecycle514.Reason.PowerSaver,
            x.states().single { it.moduleId == "connection_route_check" }.reason)
        assertTrue(x.states().single { it.moduleId == "ad_block" }.effective)
        assertNull(x.start(skipped, enabled = true, powerSaver = false))
        assertFalse(x.finishMeasurement(skipped, 13, 30))
        assertTrue(x.history().isEmpty())
        assertEquals(x.snapshot(), AndroidModuleStatus514.decode(AndroidModuleStatus514.encode(x.snapshot())))

        x.begin("b")
        x.configure("b", AndroidModuleLifecycle514.Evidence(vpn,
            AndroidManagedModules.Values(postConnectCheck = true)), 10808)
        assertTrue(x.ready("b"))
        assertEquals(10808, x.start(checkNotNull(x.claim("b")), enabled = true, powerSaver = false))
    }

    @Test fun optingOutTakesPrecedenceOverPowerSaver() {
        val x = life()
        val ticket = checkNotNull(x.claim("a"))
        assertNull(x.start(ticket, enabled = false, powerSaver = true))
        assertEquals(AndroidModuleLifecycle514.Reason.NotRequested,
            x.states().single { it.moduleId == "connection_route_check" }.reason)
    }

    @Test fun activeAndDesiredAreNotConflated() {
        val x = life(values = AndroidManagedModules.Values(trackers = true))
        val states = x.states(AndroidManagedModules.Values(ads = true)).associateBy { it.moduleId }
        val ads = states.getValue("ad_block")
        assertTrue(ads.desired == true)
        assertFalse(ads.effective)
        assertEquals(AndroidModuleLifecycle514.Reason.NextConnection, ads.reason)
        val trackers = states.getValue("anti_tracking")
        assertTrue(trackers.effective)
        assertTrue(trackers.desired == false)
    }

    @Test fun foxUdpMandatoryReportsActualBehaviorEvenWithoutOptIn() {
        val x = life(vpn.copy(path = AndroidManagedModules.PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true))
        val state = x.states().single { it.moduleId == "udp_443_block" }
        assertTrue(state.effective)
        assertEquals(AndroidModuleLifecycle514.Reason.MandatoryRule, state.reason)
    }

    @Test fun managedFoxNoOpIsNotEffectiveAndStaleFilterEvidenceCannotReplaceIt() {
        val scope = vpn.copy(path = AndroidManagedModules.PathKind.ManagedFoxBridge, udp443AlreadyEnforced = true)
        val values = AndroidManagedModules.Values(ads = true, trackers = true)
        val x = AndroidModuleLifecycle514 { 0L }
        x.begin("old")
        x.begin("new")
        x.configure("new", AndroidModuleLifecycle514.Evidence.forManagedFoxBridge(scope, values, null), null)
        x.configure("old", AndroidModuleLifecycle514.Evidence.from(scope, values), null)
        x.ready("new")
        val states = x.states().associateBy { it.moduleId }
        for (id in listOf("ad_block", "anti_tracking")) {
            val state = states.getValue(id)
            assertEquals(true, state.desired)
            assertFalse(state.effective)
            assertEquals(AndroidModuleLifecycle514.Reason.DomainRuleNotIncluded, state.reason)
        }
        assertEquals(AndroidModuleLifecycle514.Reason.MandatoryRule, states.getValue("udp_443_block").reason)
        x.invalidate()
        assertTrue(x.states().none { it.effective })
    }

    @Test fun wrongModeOwnershipAndUnknownInboundRejectOptionalCheck() {
        for (invalid in listOf(
            life(vpn.copy(mode = AndroidManagedModules.Mode.Root)),
            life(vpn.copy(path = AndroidManagedModules.PathKind.ImportedJson)),
            life(port = null),
        )) assertNull(invalid.claim("a"))
    }

    @Test fun lateOptInCannotAuthorizeAnAlreadyReadyGeneration() {
        val x = life(values = AndroidManagedModules.Values(postConnectCheck = false), port = null)
        assertFalse(x.ready("a"))
        assertNull(x.claim("a")) // No ticket to pass to start, regardless of current preference.
        val state = x.states(AndroidManagedModules.Values(postConnectCheck = true))
            .single { it.moduleId == "connection_route_check" }
        assertFalse(state.effective)
        assertTrue(x.history().isEmpty())
    }

    @Test fun optOutAndRepeatedOrLateReadyDoNotScheduleAnything() {
        val x = life()
        val claim = x.claim("a")!!
        assertNull(x.start(claim, false))
        x.ready("a")
        assertNull(x.claim("a"))
        assertNull(x.start(claim, true))
        x.invalidate()
        assertFalse(x.isCurrent(claim))
        assertTrue(x.history().isEmpty())
    }

    @Test fun concurrentReadyCallbacksCanClaimOnlyOneLeaseForTheGeneration() {
        val x = life()
        val contenders = 8
        val executor = Executors.newFixedThreadPool(contenders)
        val waiting = CountDownLatch(contenders)
        val go = CountDownLatch(1)
        try {
            val claims = (1..contenders).map {
                executor.submit<AndroidModuleLifecycle514.Ticket?> {
                    waiting.countDown()
                    check(go.await(3, TimeUnit.SECONDS))
                    // Separate calls intentionally leave the same scheduling window as the ready-token path.
                    if (x.ready("a")) x.claim("a") else null
                }
            }
            assertTrue(waiting.await(3, TimeUnit.SECONDS))
            go.countDown()
            val ticket = claims.mapNotNull { it.get(3, TimeUnit.SECONDS) }.single()
            assertEquals(10808, x.start(ticket, true))
            assertFalse(x.ready("a"))
            assertNull(x.start(ticket, true))
            assertEquals(AndroidModuleLifecycle514.Phase.Running,
                x.states().single { it.moduleId == "connection_route_check" }.phase)
            assertTrue(x.finishCancelled(ticket))
            assertFalse(x.finishMeasurement(ticket, 37, 420))
            assertEquals(1, x.statistics().cancelled)
            assertTrue(x.snapshot().recentChecks.isEmpty())
        } finally {
            go.countDown()
            executor.shutdownNow()
        }
    }

    @Test fun lateResultCannotModifyCurrentGenerationOrHistory() {
        val x = life()
        val prior = x.claim("a")!!
        assertEquals(10808, x.start(prior, true))
        x.begin("b")
        x.configure("b", AndroidModuleLifecycle514.Evidence(vpn, AndroidManagedModules.Values(postConnectCheck = true)), 10808)
        x.ready("b")
        assertFalse(x.finishMeasurement(prior, 37, 420))
        assertTrue(x.history().isEmpty())
        val next = x.claim("b")!!
        assertNull(x.start(next, true))
        assertEquals(AndroidModuleLifecycle514.Reason.Throttled, x.history().single().reason)
        assertTrue(x.snapshot().recentChecks.isEmpty())
    }

    @Test fun historyBoundsAndOneFinishPerTicket() {
        var now = 0L
        val x = AndroidModuleLifecycle514 { now }
        repeat(ModuleCatalogData514.DecisionHistoryMax + 6) { i ->
            val g = i.toString()
            x.begin(g)
            x.configure(g, AndroidModuleLifecycle514.Evidence(vpn, AndroidManagedModules.Values(postConnectCheck = true)), 10808)
            x.ready(g)
            val t = x.claim(g)!!
            assertNotNull(x.start(t, true))
            assertTrue(x.finishMeasurement(t, i.toLong() + 1L, 420))
            assertFalse(x.finishMeasurement(t, i.toLong() + 1L, 420))
            now += ModuleCatalogData514.MinProbeIntervalSeconds * 1000L
        }
        assertEquals(ModuleCatalogData514.DecisionHistoryMax, x.history().size)
        assertEquals(7L, x.history().first().sequence)
        assertEquals(420L, x.history().last().wallDurationMs)
        assertEquals((ModuleCatalogData514.DecisionHistoryMax + 6L downTo
            ModuleCatalogData514.DecisionHistoryMax + 1L).toList(), x.snapshot().recentChecks.map { it.responseMs })
        assertEquals(ModuleCatalogData514.DecisionHistoryMax, x.statistics().completed)
    }

    @Test fun clearingHistoryFencesInFlightChecksWithoutResettingRuntimeOrThrottle() {
        var clock = 0L
        val x = life(clock = { clock })
        val interval = ModuleCatalogData514.MinProbeIntervalSeconds * 1_000L
        fun next(key: String): AndroidModuleLifecycle514.Ticket {
            x.begin(key)
            x.configure(key, AndroidModuleLifecycle514.Evidence(vpn, AndroidManagedModules.Values(postConnectCheck = true)), 10808)
            assertTrue(x.ready(key))
            return x.claim(key)!!
        }

        val first = x.claim("a")!!
        assertNotNull(x.start(first, true))
        assertTrue(x.finishMeasurement(first, 31L, 420L))
        clock += interval
        val inFlight = next("in-flight")
        assertNotNull(x.start(inFlight, true))
        val before = x.snapshot().states

        x.clearCheckHistory()

        assertTrue(x.history().isEmpty())
        assertEquals(before, x.snapshot().states)
        assertTrue(x.finishMeasurement(inFlight, 37L, 420L))
        assertTrue(x.snapshot().recentChecks.isEmpty())
        assertEquals(AndroidModuleLifecycle514.Phase.Finished, x.states().last().phase)

        assertNull(x.start(next("throttled"), true))
        assertEquals(AndroidModuleLifecycle514.Reason.Throttled, x.history().single().reason)

        clock += interval
        val fresh = next("fresh")
        assertNotNull(x.start(fresh, true))
        assertTrue(x.finishMeasurement(fresh, 42L, 420L))
        assertEquals(listOf(42L), x.snapshot().recentChecks.map { it.responseMs })
    }

    @Test fun projectedRowsUseActualResponseOnlyAndExcludeCancellation() {
        var clock = 0L
        val x = life(clock = { clock })
        val successful = x.claim("a")!!
        assertNotNull(x.start(successful, true))
        assertTrue(x.finishMeasurement(successful, 37, 420))
        assertEquals(420L, x.history().single().wallDurationMs)
        fun next(): AndroidModuleLifecycle514.Ticket {
            clock += ModuleCatalogData514.MinProbeIntervalSeconds * 1_000L
            val key = "route-$clock"
            x.begin(key)
            x.configure(key, AndroidModuleLifecycle514.Evidence(vpn, AndroidManagedModules.Values(postConnectCheck = true)), 10808)
            x.ready(key)
            return x.claim(key)!!.also { assertNotNull(x.start(it, true)) }
        }
        assertTrue(x.finishMeasurement(next(), -1L, 420))
        assertTrue(x.finishFailure(next()))
        assertTrue(x.finishCancelled(next()))
        assertTrue(x.finishMeasurement(next(), 0L, 420))
        assertTrue(x.finishMeasurement(next(), AndroidModuleStatus514.MaxResponseMs + 1L, 420))
        assertEquals(listOf(
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Failed),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.NoResult),
            AndroidModuleStatus514.Check(AndroidModuleStatus514.CheckResult.Passed, 37L),
        ), x.snapshot().recentChecks)
        assertFalse("420" in AndroidModuleStatus514.encode(x.snapshot()))
    }

    @Test fun onlyAReadyOwnerCanLabelAReceiptCurrentEvenWhenTheGenerationKeyIsReused() {
        var clock = 0L
        val x = life(clock = { clock })
        val first = x.claim("a")!!
        assertNotNull(x.start(first, true))
        assertTrue(x.finishMeasurement(first, 37, 420))
        assertTrue(x.snapshot().newestIsCurrent)
        assertTrue(x.snapshot(includeHistory = false).recentChecks.isEmpty())
        assertFalse(x.snapshot(includeHistory = false).newestIsCurrent)
        assertFalse("a,37" in AndroidModuleStatus514.encode(x.snapshot()))

        x.begin("a")
        assertFalse(x.snapshot().newestIsCurrent)
        assertEquals(37L, x.snapshot().recentChecks.single().responseMs)
        x.configure("a", AndroidModuleLifecycle514.Evidence(vpn, AndroidManagedModules.Values(postConnectCheck = true)), 10808)
        assertTrue(x.ready("a"))
        assertFalse(x.snapshot().newestIsCurrent)
        clock += ModuleCatalogData514.MinProbeIntervalSeconds * 1_000L
        val active = x.claim("a")!!
        assertNotNull(x.start(active, true))
        assertFalse(x.finishMeasurement(first, 39, 420))
        assertFalse(x.snapshot().newestIsCurrent)
        assertTrue(x.finishMeasurement(active, 38, 420))
        assertTrue(x.snapshot().newestIsCurrent)
        assertEquals(listOf(38L, 37L), x.snapshot().recentChecks.map { it.responseMs })
        x.invalidate("a")
        assertFalse(x.snapshot().newestIsCurrent)
        assertEquals(2, x.snapshot().recentChecks.size)
        x.clearCheckHistory()
        assertTrue(x.snapshot().recentChecks.isEmpty())
    }

    @Test fun startupFailureDoesNotPublishAnEffectiveState() {
        val x = life()
        x.launchFailed("a")
        assertTrue(x.states().all { it.phase == AndroidModuleLifecycle514.Phase.Failed && !it.effective })
        assertNull(x.claim("a"))
        assertEquals(AndroidModuleLifecycle514.Reason.LaunchFailed, x.history().single().reason)
    }

    @Test fun diagnosticRequiresExactlyOneUnauthenticatedLoopbackSocksListener() {
        val open = """{"tag":"socks","protocol":"socks","listen":"127.0.0.1","port":10808,"settings":{"auth":"noauth"}}"""
        assertEquals(10808, ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[$open]}"""))
        assertEquals(10808, ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[${open.replace("\"protocol\":\"socks\"", "\"protocol\":\"mixed\"")}]}"""))
        assertNull(ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[$open,$open]}"""))
        assertNull(ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[${open.replace("127.0.0.1","0.0.0.0")}]}"""))
        assertNull(ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[${open.replace("noauth","password")}]}"""))
        assertNull(ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[${open.replace("10808","0")}]}"""))
        assertNull(ActiveRouteDiagnostic514.eligiblePort("""{"inbounds":[]}"""))
    }
}
