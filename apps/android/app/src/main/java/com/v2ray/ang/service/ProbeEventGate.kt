package com.v2ray.ang.service

/** Per batch: terminal acknowledgement follows every admitted persistence operation.
 * Closing never waits on the service/UI thread for a storage operation. */
internal class ProbeEventGate {
    private val lock = Any()
    private var accepting = true
    private var inFlight = 0
    private var onDrained: (() -> Unit)? = null

    fun deliver(action: () -> Unit): Boolean {
        synchronized(lock) {
            if (!accepting) return false
            inFlight++
        }
        try {
            action()
        } finally {
            val completion = synchronized(lock) {
                inFlight--
                takeCompletionIfDrained()
            }
            completion?.invoke()
        }
        return true
    }

    /** Exactly one terminal caller wins. Reject new events immediately, stop the worker,
     * then acknowledge once the already admitted effects are complete. */
    fun terminate(stop: () -> Unit = {}, complete: () -> Unit): Boolean {
        synchronized(lock) {
            if (!accepting) return false
            accepting = false
        }
        try {
            stop()
        } finally {
            val completion = synchronized(lock) {
                onDrained = complete
                takeCompletionIfDrained()
            }
            completion?.invoke()
        }
        return true
    }

    private fun takeCompletionIfDrained(): (() -> Unit)? =
        if (inFlight == 0) onDrained.also { onDrained = null } else null
}
