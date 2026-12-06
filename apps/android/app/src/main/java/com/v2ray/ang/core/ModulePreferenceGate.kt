package com.v2ray.ang.core

import java.io.File
import java.io.IOException
import java.io.RandomAccessFile
import java.nio.channels.OverlappingFileLockException
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.util.UUID
import java.util.concurrent.TimeUnit
import java.util.concurrent.locks.ReentrantLock

internal class ModulePreferenceGate(private val file: File) {
    private companion object {
        // Do not open a second channel to the same lock in this JVM while a transaction owns
        // it. Some platforms can release process locks when an additional descriptor closes.
        val moduleGate = ReentrantLock()
    }

    private val epoch = file.resolveSibling("connection-module-preferences.epoch")

    // Caller holds run(). This marker is never in the raw MMKV store or in its backup.
    fun currentArchiveEpoch(): String? {
        if (!epoch.exists()) return ""
        if (epoch.length() != 36L) return null
        val value = epoch.readText(Charsets.US_ASCII)
        return value.takeIf {
            try { UUID.fromString(it).toString() == it } catch (_: IllegalArgumentException) { false }
        }
    }

    /** Invalidate pending device-local edits before even an identical archive can be restored. */
    fun invalidateArchiveEpoch() {
        val temp = File.createTempFile("module-epoch-", ".tmp", epoch.parentFile)
        try {
            temp.outputStream().use { output ->
                output.write(UUID.randomUUID().toString().toByteArray(Charsets.US_ASCII))
                output.fd.sync()
            }
            Files.move(temp.toPath(), epoch.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } finally {
            // Only our private staging file; never remove the previous marker.
            temp.delete()
        }
    }

    /**
     * All module writes and manual MMKV backup/restore share this app-private lock. Never hold
     * an MMKV native lock around a Java callback: its internal thread/process lock ordering
     * would then be reversed. Unrelated setting APIs do not need this separate lock.
     */
    fun <T> run(waitMillis: Long, block: () -> T): T? {
        if (moduleGate.isHeldByCurrentThread) return null
        val started = System.nanoTime()
        fun expired() = System.nanoTime() - started >= TimeUnit.MILLISECONDS.toNanos(waitMillis)
        val admitted = try { moduleGate.tryLock(waitMillis, TimeUnit.MILLISECONDS) } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
            return null
        }
        if (!admitted) return null
        try {
            return RandomAccessFile(file, "rw").use { handle ->
                val channel = handle.channel
                while (true) {
                    val lock = try { channel.tryLock() } catch (_: OverlappingFileLockException) { null }
                    if (lock != null) return@use lock.use { block() }
                    if (expired()) return@use null
                    Thread.sleep(5)
                }
                @Suppress("UNREACHABLE_CODE")
                null
            }
        } catch (_: IOException) {
            return null
        } catch (_: SecurityException) {
            return null
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
            return null
        } finally {
            moduleGate.unlock()
        }
    }
}
