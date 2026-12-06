package com.v2ray.ang.core

import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.AndroidManagedModules.Values
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNotEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertSame
import org.junit.jupiter.api.Test

class ModulePreferenceRecordTest {
    @Test fun generatedLaunchRequiresAValidSnapshotAndRawDoesNotReadTheStore() {
        assertSame(ModuleLaunchAdmission.Excluded, ModuleLaunchAdmission.prepare(false) { error("raw read") })
        assertSame(ModuleLaunchAdmission.Unavailable, ModuleLaunchAdmission.prepare(true) { null })
        var reads = 0
        val prefs = ModulePreferenceRecord.legacy(Values(ads = true, udp443 = true))
        val prepared = ModuleLaunchAdmission.prepare(true) { reads++; prefs } as ModuleLaunchAdmission.Ready
        assertEquals(1, reads)
        assertEquals(prefs.values, prepared.snapshot.values)
        assertEquals(0L, prepared.snapshot.revision)
    }

    @Test fun exactLegacySeedAndBatchChangeKeepUnrelatedModules() {
        val legacy = ModulePreferenceRecord.legacy(Values(trackers = true))
        val next = requireNotNull(legacy.next(mapOf(Module.Ads to true, Module.PostConnectCheck to true)))
        assertEquals(1L, next.revision)
        assertEquals(Values(ads = true, trackers = true, postConnectCheck = true), next.values)
        assertEquals(next, ModulePreferenceRecord.decode(next.encode()))
        assertSame(next, next.next(mapOf(Module.Trackers to true)))
    }

    @Test fun rejectsUnknownCorruptOrUnboundedVersionsWithoutRepair() {
        val sample = requireNotNull(ModulePreferenceRecord.legacy(Values()).next(mapOf(Module.Ads to true)))
        assertNull(ModulePreferenceRecord.decode(sample.encode().replaceFirst("1:", "2:")))
        assertNull(ModulePreferenceRecord.decode(sample.encode() + ":1"))
        assertNull(ModulePreferenceRecord.decode(sample.encode().dropLast(1) + "x"))
        assertNull(ModulePreferenceRecord.decode(sample.copy(revision = 0).encode()))
        assertNull(ModulePreferenceRecord.decode("A".repeat(200)))
        assertNull(sample.copy(revision = Long.MAX_VALUE).next(mapOf(Module.Ads to false)))
    }

    @Test fun changingAndRestoringTheSameValuesDoesNotReuseIdentity() {
        val seed = ModulePreferenceRecord.legacy(Values())
        val first = requireNotNull(seed.next(mapOf(Module.Udp443 to true)))
        val second = requireNotNull(first.next(mapOf(Module.Udp443 to false)))
        val third = requireNotNull(second.next(mapOf(Module.Udp443 to true)))
        assertEquals(first.values, third.values)
        assertNotEquals(first.token, third.token)
        assertEquals(3L, third.revision)
    }
}
