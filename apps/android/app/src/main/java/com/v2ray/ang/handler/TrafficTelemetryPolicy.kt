package com.v2ray.ang.handler

/** Display telemetry only: this never controls the tunnel, its health checks, or its counters. */
internal object TrafficTelemetryPolicy {
    const val QUERY_INTERVAL_MS = 1_000L
    fun shouldPoll(coreRunning: Boolean, screenInteractive: Boolean?): Boolean =
        coreRunning && screenInteractive != false

    /** New/reopened UI clients get a snapshot explicitly; idle ticks need no repeated IPC. */
    fun shouldPublish(previous: Pair<Long, Long>?, current: Pair<Long, Long>): Boolean = previous != current
}
