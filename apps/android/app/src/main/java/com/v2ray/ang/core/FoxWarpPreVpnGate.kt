package com.v2ray.ang.core

import android.content.Context
import android.os.Process
import android.system.Os
import android.system.OsConstants
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.Closeable
import java.io.File
import java.io.FileOutputStream
import java.nio.channels.FileLock

/** One process-safe lease, held either while preparing WARP or for an active app TUN. */
internal object FoxWarpPreVpnGate {
    private const val LOCK = "fox-owned-warp-vpn.lock"
    private const val OWNER_RW = 0x180
    private const val PRIVATE_MODE_MASK = 0x1ff
    private const val CA_LIMIT = 2 * 1024 * 1024

    class Lease internal constructor(private val stream: FileOutputStream, private val lock: FileLock) : Closeable {
        fun held(): Boolean = lock.isValid
        override fun close() {
            try { lock.release() } finally { stream.close() }
        }
    }

    /** Package without our dedicated binary keeps the original startup path. */
    fun requiresVpnLease(context: Context): Boolean = FoxWarpInstall.pinnedDigest(context) != null

    fun tryAcquire(context: Context): Lease? {
        var stream: FileOutputStream? = null
        return try {
            val root = context.noBackupFilesDir.canonicalFile
            val file = File(root, LOCK)
            if (file != file.canonicalFile) return null
            val fd = Os.open(file.path, OsConstants.O_CREAT or OsConstants.O_WRONLY or
                OsConstants.O_NOFOLLOW or OsConstants.O_CLOEXEC, OWNER_RW)
            val opened = FileOutputStream(fd)
            stream = opened
            val info = Os.fstat(fd)
            if (!OsConstants.S_ISREG(info.st_mode) || info.st_uid != Process.myUid() ||
                info.st_mode and PRIVATE_MODE_MASK != OWNER_RW) return null
            val lock = opened.channel.tryLock() ?: return null
            Lease(opened, lock).also { stream = null }
        } catch (_: Exception) {
            null
        } finally {
            stream?.let { runCatching { it.close() } }
        }
    }

    /** Called only after an explicit preparation click, not from connect, boot or background work. */
    suspend fun prepare(context: Context): Boolean = withContext(Dispatchers.IO) {
        val pin = FoxWarpInstall.pinnedDigest(context) ?: return@withContext false
        val lease = tryAcquire(context) ?: return@withContext false
        lease.use {
            val bundle = runCatching {
                // App-signed Mozilla roots, not ad-hoc user credentials, downloaded
                // PEM, or the user's own manually installed Android trust roots.
                context.assets.open("mozilla_roots.pem").use readBundle@{ input ->
                    val bytes = ByteArray(CA_LIMIT + 1)
                    var size = 0
                    while (size < bytes.size) {
                        val count = input.read(bytes, size, bytes.size - size)
                        if (count < 0) break
                        if (count == 0) return@readBundle null
                        size += count
                    }
                    bytes.copyOf(size).takeIf { it.size in 1..CA_LIMIT }
                }
            }.getOrNull() ?: return@withContext false
            FoxOwnedEnrollmentStore.provision(context, pin, bundle, lease::held)
        }
    }
}
