package com.v2ray.ang.core

import java.io.BufferedReader
import java.io.IOException
import java.io.StringReader
import java.util.concurrent.CancellationException
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertSame
import org.junit.jupiter.api.Assertions.assertThrows
import org.junit.jupiter.api.Test

class FoxSessionEventsTest {
    @Test
    fun rejectsMalformedAndFailedStorageEventsButStillProcessesLaterOnes() {
        val accepted = mutableListOf<String>()
        var rejected = 0

        drainFoxSessionEvents(
            "malformed\nstate-write-failed\nvalid-quota\nvalid-state\n".reader().buffered(),
            isStopped = { false },
            onRejected = { rejected++ },
        ) { line ->
            when (line) {
                "malformed" -> throw IllegalArgumentException("bad event")
                "state-write-failed" -> throw IOException("store rejected event")
                else -> accepted += line
            }
        }

        assertEquals(2, rejected)
        assertEquals(listOf("valid-quota", "valid-state"), accepted)
    }

    @Test
    fun cancellationIsNotCountedAsAnEventRejection() {
        val canceled = CancellationException("fixture cancellation")
        val caught = assertThrows(CancellationException::class.java) {
            drainFoxSessionEvents("first\nsecond".reader().buffered(), { false }, {
                error("Cancellation is not a rejected session event")
            }) {
                assertEquals("first", it)
                throw canceled
            }
        }
        assertSame(canceled, caught)
    }

    @Test
    fun shutdownStopsHandlingEventsAndReadErrorsAreNotTreatedAsBadEvents() {
        var seen = 0
        drainFoxSessionEvents("first\nsecond".reader().buffered(), { seen > 0 }, {
            error("Shutdown is not an event rejection")
        }) { seen++ }
        assertEquals(1, seen)

        val broken = object : BufferedReader(StringReader("")) {
            override fun readLine(): String? = throw IOException("read failed")
        }
        assertThrows(IOException::class.java) {
            drainFoxSessionEvents(broken, { false }, { error("Read is outside event handling") }) {
                error("No event was read")
            }
        }
    }
}
