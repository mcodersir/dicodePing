package com.v2ray.ang.core

import java.io.File
import java.nio.file.Files
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertFalse
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Assertions.assertTrue
import org.junit.jupiter.api.Test
import org.junit.jupiter.api.io.TempDir

class ModulePreferenceGateTest {
    @TempDir lateinit var directory: File

    @Test fun exclusiveGateSerializesSiblingWriterAndBackups() {
        val path = directory.resolve("owned-setting.lock")
        val first = ModulePreferenceGate(path)
        val second = ModulePreferenceGate(path)
        val started = CountDownLatch(1)
        val end = CountDownLatch(1)
        val entered = AtomicBoolean(false)
        val owner = Thread {
            first.run(50) {
                started.countDown()
                check(end.await(3, TimeUnit.SECONDS))
            }
        }
        owner.start()
        try {
            assertTrue(started.await(3, TimeUnit.SECONDS))
            assertNull(second.run(30) { entered.set(true) })
            assertFalse(entered.get())
        } finally {
            end.countDown()
            owner.join(3_000)
        }
        assertEquals(7, second.run(100) { 7 })
    }

    @Test fun restoreIdentityIsUniqueUnbackedAndCannotBeReentered() {
        val path = directory.resolve("owned-setting.lock")
        val owner = ModulePreferenceGate(path)
        val before = owner.run(150) { owner.currentArchiveEpoch() }
        assertEquals("", before)
        val next = owner.run(150) {
            assertNull(owner.run(1) { error("must not reenter") })
            owner.invalidateArchiveEpoch()
            owner.currentArchiveEpoch()
        }
        assertEquals(36, next?.length)
        assertEquals(next, ModulePreferenceGate(path).run(150) { owner.currentArchiveEpoch() })
        val restoredAgain = owner.run(150) {
            owner.invalidateArchiveEpoch()
            owner.currentArchiveEpoch()
        }
        assertTrue(next != restoredAgain)
    }

    @Test fun sameStoredFixtureBytesNeedTheCurrentUnserializedEpochForCas() {
        val gate = ModulePreferenceGate(directory.resolve("owned-setting.lock"))
        val seed = checkNotNull(ModulePreferenceRecord.legacy(AndroidManagedModules.Values()).next(
            mapOf(AndroidManagedModules.Module.Udp443 to true),
        ))
        val rawBytes = seed.encode()
        fun readExact() = gate.run(150) {
            ModulePreferenceRecord.decode(rawBytes)?.copy(archiveEpoch = checkNotNull(gate.currentArchiveEpoch()))
        }

        assertEquals(seed, readExact())
        gate.run(150) { gate.invalidateArchiveEpoch() }
        val onDisk = checkNotNull(readExact())
        assertEquals(rawBytes, onDisk.encode())
        assertFalse(seed == onDisk, "Exact CAS must reject a synthetic seed after restore.")
        assertEquals(onDisk, readExact(), "A read-back from the current gate owns this fixture revision.")

        gate.run(150) { gate.invalidateArchiveEpoch() }
        val restoredAgain = checkNotNull(readExact())
        assertEquals(rawBytes, restoredAgain.encode())
        assertFalse(onDisk == restoredAgain, "An older real receipt must fail after a subsequent restore.")
    }

    @Test fun helperHandlesAnotherProcessHoldingTheSameRealLock() {
        // Use the platform JVM, not a network service or device.
        val lock = directory.resolve("ipc.lock")
        val ready = directory.resolve("ready")
        val finish = directory.resolve("finish")
        val javaBin = File(System.getProperty("java.home"), "bin/java").absolutePath
        val fixture = directory.resolve("Held.java")
        fixture.writeText("""
            import java.io.*;
            import java.nio.file.*;
            class Held {
              public static void main(String[] args) throws Exception {
                try (var file = new RandomAccessFile(args[0], "rw");
                     var lock = file.getChannel().lock()) {
                  Files.createFile(Path.of(args[1]));
                  long start = System.nanoTime();
                  while (!Files.exists(Path.of(args[2]))) {
                    if (System.nanoTime() - start > 10000000000L) System.exit(2);
                    Thread.sleep(10);
                  }
                }
              }
            }
        """.trimIndent())
        val process = ProcessBuilder(javaBin, fixture.path, lock.path, ready.path, finish.path)
            .redirectErrorStream(true).start()
        try {
            val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(8)
            while (!ready.isFile && process.isAlive && System.nanoTime() < deadline) Thread.sleep(20)
            assertTrue(ready.isFile, "fixture did not acquire the real file lock")
            val gate = ModulePreferenceGate(lock)
            assertNull(gate.run(30) { error("must not enter") })
            Files.createFile(finish.toPath())
            assertTrue(process.waitFor(5, TimeUnit.SECONDS))
            assertEquals(0, process.exitValue())
            assertEquals("released", gate.run(250) { "released" })
        } finally {
            process.destroyForcibly()
        }
    }
}
