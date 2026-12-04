package com.v2ray.ang.ui.backup

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir
import java.io.File
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class LocalBackupRestoreTest {
    @TempDir lateinit var cacheDir: File

    @Test
    fun rejectsAnEmptyRestoreWithoutRestartingOrKeepingStagedFiles() {
        val archive = File(cacheDir, "no-installed-stores.zip").apply {
            ZipOutputStream(outputStream()).use { }
        }
        var notifications = 0
        assertFalse(restoreLocalBackup(cacheDir, archive, restoreStores = { source ->
            assertTrue(File(source).isDirectory)
            assertTrue(File(source).listFiles().orEmpty().isEmpty())
            0L
        }) { notifications++ })
        assertEquals(0, notifications)
        assertEquals(listOf(archive.name), cacheDir.list().orEmpty().toList())
    }

    @Test
    fun appliesAValidFixtureBeforeNotifyingAndRemovesItsStagingDirectory() {
        val archive = File(cacheDir, "valid-fixture.zip").apply {
            ZipOutputStream(outputStream()).use { zip ->
                zip.putNextEntry(ZipEntry("fixture-store"))
                zip.write("test-only-value".toByteArray())
                zip.closeEntry()
            }
        }
        val events = mutableListOf<String>()
        assertTrue(restoreLocalBackup(cacheDir, archive, restoreStores = { source ->
            assertEquals("test-only-value", File(source, "fixture-store").readText())
            events += "restored"
            1L
        }) { events += "applied" })
        assertEquals(listOf("restored", "applied"), events)
        assertEquals(listOf(archive.name), cacheDir.list().orEmpty().toList())
    }
}
