package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidVpnLockdownEvidence514.Flags
import com.v2ray.ang.core.AndroidVpnLockdownEvidence514.Status
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.util.concurrent.CancellationException

class AndroidVpnLockdownEvidence514Test {
    private val on = Flags(alwaysOn = true, lockdown = true)

    @Test fun api28AndMissingOwnerNeverReadSystemFlags() {
        assertEquals(Status.UnsupportedApi,
            AndroidVpnLockdownEvidence514.observe(28, { error("must not check owner") }) { error("must not read") })
        var reads = 0
        assertEquals(Status.NoReadyOwner,
            AndroidVpnLockdownEvidence514.observe(29, { false }) { reads++; on })
        assertEquals(0, reads)
    }

    @Test fun onlyTwoConsistentPositiveFlagsAreConfirmed() {
        val cases = mapOf(
            on to Status.ConfirmedOsLockdown,
            Flags(true, false) to Status.LockdownDisabled,
            Flags(false, false) to Status.AlwaysOnDisabled,
            Flags(false, true) to Status.SystemFlagsUnstable,
        )
        for ((flags, expected) in cases) {
            var reads = 0
            assertEquals(expected, AndroidVpnLockdownEvidence514.observe(29, { true }) { reads++; flags })
            assertEquals(2, reads)
        }
        var first = true
        assertEquals(Status.SystemFlagsUnstable, AndroidVpnLockdownEvidence514.observe(36, { true }) {
            if (first) on.also { first = false } else Flags(true, false)
        })
    }

    @Test fun replacementOrRevocationBeforeOrAfterSecondReadIsNotConfirmed() {
        for (loseAt in listOf(2, 3)) {
            var turn = 0
            var reads = 0
            assertEquals(Status.OwnerChanged,
                AndroidVpnLockdownEvidence514.observe(36, { ++turn < loseAt }) { reads++; on })
            assertEquals(loseAt - 1, reads)
        }
    }

    @Test fun wireCarriesOnlyAnExactVersionedStatus() {
        for (status in Status.entries) {
            val encoded = AndroidVpnLockdownEvidence514.encode(status)
            assertEquals(status, AndroidVpnLockdownEvidence514.decode(encoded))
            assertNull(AndroidVpnLockdownEvidence514.decode(encoded + ",profile"))
        }
        assertNull(AndroidVpnLockdownEvidence514.decode("DMR4:ConfirmedOsLockdown"))
        assertNull(AndroidVpnLockdownEvidence514.decode("DVL1:"))
        assertNull(AndroidVpnLockdownEvidence514.decode("DVL1:confirmedoslockdown"))
    }

    @Test fun unavailableFrameworkResultMakesNoClaimAndCancellationPropagates() {
        val denied = AndroidVpnLockdownEvidence514.observe(36, { true }) { throw SecurityException("private") }
        assertEquals(Status.SystemFlagsUnavailable, denied)
        assertThrows(CancellationException::class.java) {
            AndroidVpnLockdownEvidence514.observe(36, { true }) { throw CancellationException() }
        }
    }
}
