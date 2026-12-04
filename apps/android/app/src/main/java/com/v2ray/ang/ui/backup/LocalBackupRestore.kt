package com.v2ray.ang.ui.backup

import com.v2ray.ang.util.ZipUtil
import java.io.File
import java.nio.file.Files

/** Restore in isolated staging; don't reload settings or restart VPN on a no-op restore. */
internal fun restoreLocalBackup(
    cacheDir: File,
    zipFile: File,
    restoreStores: (String) -> Long,
    extract: (File, String) -> Boolean = ZipUtil::unzipToFolder,
    onApplied: () -> Unit,
): Boolean {
    val directory = Files.createTempDirectory(cacheDir.toPath(), "dicode-restore-").toFile()
    try {
        if (!extract(zipFile, directory.absolutePath)) return false
        if (restoreStores(directory.absolutePath) <= 0) return false
        onApplied()
        return true
    } finally {
        directory.deleteRecursively()
    }
}
