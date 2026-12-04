package com.v2ray.ang.ui.backup

import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import com.tencent.mmkv.MMKV
import com.v2ray.ang.util.ZipUtil
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.nio.file.Files
import java.util.zip.ZipOutputStream

@RunWith(AndroidJUnit4::class)
class LocalBackupMmkvNativeTest {
    @Test fun zippedNativeStoreRestoresInAnIsolatedRootWithoutTouchingLiveSettings() {
        val context = InstrumentationRegistry.getInstrumentation().targetContext
        val root = Files.createTempDirectory(context.cacheDir.toPath(), "dicode-mmkv-test-").toFile()
        val source = File(root, "source").apply { check(mkdir()) }
        val destination = File(root, "destination").apply { check(mkdir()) }
        val snapshot = File(root, "snapshot").apply { check(mkdir()) }
        val staging = File(root, "staging").apply { check(mkdir()) }
        val good = File(root, "valid.zip")
        val empty = File(root, "empty.zip")
        val id = "isolated-backup-fixture"
        val key = "test-marker"
        fun write(dir: File, value: String) {
            val store = MMKV.mmkvWithID(id, dir.absolutePath)
            try {
                assertTrue(store.encode(key, value))
                store.sync()
            } finally {
                store.close()
            }
        }
        fun read(dir: File): String? {
            val store = MMKV.mmkvWithID(id, dir.absolutePath)
            return try { store.decodeString(key) } finally { store.close() }
        }
        var notifications = 0
        fun restore(archive: File): Boolean = restoreLocalBackup(staging, archive, restoreStores = {
            if (MMKV.restoreOneMMKVFromDirectory(id, it, destination.absolutePath)) 1L else 0L
        }) { notifications++ }
        try {
            write(source, "original")
            write(destination, "existing")
            assertTrue(MMKV.backupOneToDirectory(id, snapshot.absolutePath, source.absolutePath))
            assertTrue(ZipUtil.zipFromFolder(snapshot.absolutePath, good.absolutePath))
            ZipOutputStream(empty.outputStream()).use { }
            assertEquals("existing", read(destination))
            assertFalse(restore(empty))
            assertEquals(0, notifications)
            assertEquals("existing", read(destination))
            assertTrue(staging.listFiles().orEmpty().isEmpty())
            assertTrue(restore(good))
            assertEquals(1, notifications)
            assertEquals("original", read(destination))
            assertTrue(staging.listFiles().orEmpty().isEmpty())
        } finally {
            root.deleteRecursively()
        }
    }
}
