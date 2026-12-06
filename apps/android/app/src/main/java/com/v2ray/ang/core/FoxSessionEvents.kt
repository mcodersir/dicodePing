package com.v2ray.ang.core

import java.io.BufferedReader
import java.util.concurrent.CancellationException

/** A bad event must not turn a live helper's stdout into an abandoned pipe. */
internal fun drainFoxSessionEvents(
    source: BufferedReader,
    isStopped: () -> Boolean,
    onRejected: () -> Unit,
    handle: (String) -> Unit,
) {
    source.use { reader ->
        while (!isStopped()) {
            val line = reader.readLine() ?: break
            if (isStopped()) break
            try {
                handle(line)
            } catch (e: CancellationException) {
                throw e
            } catch (e: InterruptedException) {
                Thread.currentThread().interrupt()
                throw e
            } catch (_: Exception) {
                // Report rejection without exposing session JSON or store exceptions.
                if (!isStopped()) onRejected()
            }
        }
    }
}
