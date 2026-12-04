package com.v2ray.ang.ui.settings

import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test

class OptionalCorePackagePolicyTest {
    private val appId = "ir.dicode.ping.fdroid"
    private val installed = setOf("fixture-sha256")

    @Test
    fun acceptsOnlyTheMatchingSameVersionFullEditionIdentity() {
        assertTrue(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", "5.1.3", installed, installed))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 16, "5.1.3", "5.1.3", installed, installed))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 18, "5.1.3", "5.1.3", installed, installed))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", "5.1.4", installed, installed))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, "ir.dicode.ping.tv", 17, 17, "5.1.3", "5.1.3", installed, installed))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", "5.1.3", installed, setOf("other")))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", "5.1.3", emptySet(), emptySet()))
    }

    @Test
    fun requiresBothCoresForASupportedAbi() {
        val supported = arrayOf("arm64-v8a", "armeabi-v7a")
        val split = setOf("lib/arm64-v8a/libsingbox.so", "lib/armeabi-v7a/libaether.so")
        val complete = split + "lib/arm64-v8a/libaether.so"
        assertFalse(OptionalCorePackagePolicy.hasFullCores(supported, split::contains))
        assertTrue(OptionalCorePackagePolicy.hasFullCores(supported, complete::contains))
        assertFalse(OptionalCorePackagePolicy.hasFullCores(arrayOf("x86_64"), complete::contains))
    }
}
