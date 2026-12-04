package com.v2ray.ang.ui.settings

import java.nio.file.Files
import java.nio.file.Path
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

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
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", "5.1.3", installed, installed + "extra-signer"))
        assertFalse(OptionalCorePackagePolicy.compatible(appId, appId, 17, 17, "5.1.3", null, installed, installed))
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

    @Test
    fun rejectsMissingAndEmptyPayloadsInArchive(@TempDir temp: Path) {
        val supported = arrayOf("arm64-v8a")
        val singBox = "lib/arm64-v8a/libsingbox.so"
        val aether = "lib/arm64-v8a/libaether.so"

        fun archive(name: String, entries: Map<String, ByteArray>): java.io.File {
            val file = temp.resolve(name)
            ZipOutputStream(Files.newOutputStream(file)).use { zip ->
                entries.forEach { (entry, bytes) ->
                    zip.putNextEntry(ZipEntry(entry))
                    zip.write(bytes)
                    zip.closeEntry()
                }
            }
            return file.toFile()
        }

        val fixture = byteArrayOf(1, 2, 3)
        val missing = archive("missing.apk", mapOf(singBox to fixture))
        val empty = archive("empty.apk", mapOf(singBox to fixture, aether to byteArrayOf()))
        val complete = archive("complete.apk", mapOf(singBox to fixture, aether to fixture))
        assertFalse(OptionalCorePackagePolicy.archiveIncludesFullCores(missing, supported))
        assertFalse(OptionalCorePackagePolicy.archiveIncludesFullCores(empty, supported))
        assertTrue(OptionalCorePackagePolicy.archiveIncludesFullCores(complete, supported))
        assertFalse(OptionalCorePackagePolicy.archiveIncludesFullCores(complete, arrayOf("x86_64")))
    }

    @Test
    fun cancelsOnlyTheTrackedTransferAndRetainsTrackingIfRemovalThrows() {
        val events = mutableListOf<String>()
        val clear = { events.add("clear"); Unit }
        cancelOptionalDownload(-1, { events.add("not tracked"); 0 }, clear)
        assertTrue(events.isEmpty())

        assertThrows(IllegalStateException::class.java) {
            cancelOptionalDownload(42, {
                events.add("remove $it")
                throw IllegalStateException("fixture removal failure")
            }, clear)
        }
        assertEquals(listOf("remove 42"), events)

        cancelOptionalDownload(42, { events.add("remove $it"); 0 }, clear)
        assertEquals(listOf("remove 42", "remove 42", "clear"), events)
    }
}
