package com.v2ray.ang.service

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class VpnSplitTunnelPolicyTest {
    private val self = "example.owner"
    private val selected = "example.selected"
    private val missing = "example.unavailable"

    private class BuilderDouble(private val installed: Set<String>) {
        val addedAllow = mutableListOf<String>()
        val addedDeny = mutableListOf<String>()
        var attempts = 0

        fun allow(name: String): Boolean {
            check(addedDeny.isEmpty())
            if (name !in installed) return false
            addedAllow += name
            return true
        }

        fun deny(name: String): Boolean {
            check(addedAllow.isEmpty())
            if (name !in installed) return false
            addedDeny += name
            return true
        }

        fun configure(plan: VpnSplitTunnelPolicy) = plan.configure(::allow, ::deny)

        fun open(): String = "fixture-fd".also {
            attempts++
        }
    }

    @Test
    fun disabledOnlyExcludesOwnServiceAndDoesNotClaimSplitTunnel() {
        val builder = BuilderDouble(setOf(self, selected))
        val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.Disabled, setOf(selected))
        val (fd, receipt) = builder.configure(plan).establish(builder::open)
        assertEquals("fixture-fd", fd)
        assertEquals(listOf(self), builder.addedDeny)
        assertTrue(builder.addedAllow.isEmpty())
        assertFalse(receipt.hasAppExceptions)
        assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.Disabled, 0, 0), receipt)
    }

    @Test
    fun allowOnlyNeverOpensAnEmptySelfOnlyOrUnavailableSelection() {
        for (selection in listOf(emptySet(), setOf(self), setOf(missing), setOf(self, missing))) {
            val builder = BuilderDouble(setOf(self))
            val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.AllowSelected, selection)
            val error = assertThrows(VpnSplitPolicyRejected::class.java) {
                builder.configure(plan).establish(builder::open)
            }
            assertFalse(error.message.orEmpty().contains(missing))
            assertEquals(0, builder.attempts)
            assertTrue(builder.addedAllow.isEmpty())
            assertTrue(builder.addedDeny.isEmpty())
        }
    }

    @Test
    fun partialAllowAcceptsOnlyInstalledSelectionAndReportsActualCoverage() {
        val builder = BuilderDouble(setOf(self, selected, "example.unselected"))
        val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.AllowSelected, setOf(self, missing, selected))
        val (_, receipt) = builder.configure(plan).establish(builder::open)
        assertEquals(listOf(selected), builder.addedAllow)
        assertTrue(builder.addedDeny.isEmpty())
        assertTrue(receipt.hasAppExceptions)
        assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.AllowSelected, 1, 1), receipt)
    }

    @Test
    fun bypassInstallsOwnAndSelectedExclusionsAndDoesNotMutateSource() {
        val original = mutableSetOf(selected, self)
        val builder = BuilderDouble(setOf(self, selected))
        val (_, receipt) = builder.configure(
            VpnSplitTunnelPolicy(self, VpnSplitMode.BypassSelected, original),
        ).establish(builder::open)
        assertEquals(setOf(selected, self), original)
        assertEquals(listOf(self, selected), builder.addedDeny)
        assertTrue(builder.addedAllow.isEmpty())
        assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.BypassSelected, 1, 0), receipt)
    }

    @Test
    fun bypassDoesNotSilentlyDropUnavailableExplicitExclusion() {
        val builder = BuilderDouble(setOf(self))
        val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.BypassSelected, setOf(missing))
        assertThrows(VpnSplitPolicyRejected::class.java) {
            builder.configure(plan).establish(builder::open)
        }
        assertEquals(0, builder.attempts)
        assertEquals(listOf(self), builder.addedDeny)
    }

    @Test
    fun emptyBypassHasNoAppExceptions() {
        val builder = BuilderDouble(setOf(self))
        val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.BypassSelected, emptySet())
        val (_, receipt) = builder.configure(plan).establish(builder::open)
        assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.BypassSelected, 0, 0), receipt)
        assertFalse(receipt.hasAppExceptions)
    }

    @Test
    fun ipv4RetryUsesOriginalSelectionAndMustEstablishBeforeItReceipts() {
        val settings = mutableSetOf(selected, missing)
        val plan = VpnSplitTunnelPolicy(self, VpnSplitMode.AllowSelected, settings)
        val firstBuilder = BuilderDouble(setOf(selected, missing))
        val firstAttempt = firstBuilder.configure(plan)
        assertThrows(IllegalStateException::class.java) { firstAttempt.establish<String> { null } }
        settings.clear()
        settings.add("example.added.during.start")
        val fallback = BuilderDouble(setOf(selected, "example.added.during.start"))
        val (_, receipt) = fallback.configure(plan).establish(fallback::open)
        assertEquals(listOf(selected), fallback.addedAllow)
        assertEquals(AppliedVpnSplitTunnel(VpnSplitMode.AllowSelected, 1, 1), receipt)
        val emptyFallback = BuilderDouble(setOf("example.added.during.start"))
        assertThrows(VpnSplitPolicyRejected::class.java) {
            emptyFallback.configure(plan).establish(emptyFallback::open)
        }
        assertEquals(0, emptyFallback.attempts)
    }

    @Test
    fun unavailableOwnExclusionRejectsUnrestrictedConnection() {
        val builder = BuilderDouble(setOf(selected))
        assertThrows(VpnSplitPolicyRejected::class.java) {
            builder.configure(VpnSplitTunnelPolicy(self, VpnSplitMode.Disabled, emptySet())).establish(builder::open)
        }
        assertEquals(0, builder.attempts)
    }
}
