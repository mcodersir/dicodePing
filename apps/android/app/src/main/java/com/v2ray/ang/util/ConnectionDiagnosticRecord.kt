package com.v2ray.ang.util

internal enum class DiagnosticEntryRoute {
    FOX_DIRECT, FOX_VIA_WARP, FOX_ENTRY_UNKNOWN, NON_FOX, UNAVAILABLE;

    companion object {
        fun fromFoxState(foxPresent: Boolean, entryRoute: String?): DiagnosticEntryRoute = when {
            !foxPresent -> NON_FOX
            entryRoute == "fox-direct" -> FOX_DIRECT
            entryRoute == "fox-via-warp" -> FOX_VIA_WARP
            else -> FOX_ENTRY_UNKNOWN
        }
    }
}

internal enum class ConnectionDiagnosticEvent {
    READY, RELOAD_STARTED, RELOAD_FAILED, STOPPING, FOX_HELPER_EXITED,
    MANUAL_DELAY_SUCCEEDED, MANUAL_DELAY_FAILED, MANUAL_DELAY_CORE_NOT_READY
}

internal object ConnectionDiagnosticRecord {
    private const val MAX_DURATION_MS = 600_000L
    private val events = ConnectionDiagnosticEvent.entries.joinToString("|")
    private val routes = DiagnosticEntryRoute.entries.joinToString("|")
    private val trusted = Regex(
        "elapsed_since_boot_ms=[0-9]{1,19} event=(?:$events) entry=(?:$routes)(?: duration_ms=[0-9]{1,6})?"
    )

    /** Time spent in the owned core launch, not DNS, site reachability or total connection time. */
    fun coreLaunchDuration(startElapsedMs: Long, readyElapsedMs: Long): Long? {
        if (startElapsedMs < 0 || readyElapsedMs < startElapsedMs) return null
        return (readyElapsedMs - startElapsedMs).takeIf { it <= MAX_DURATION_MS }
    }

    fun format(
        elapsedSinceBootMs: Long,
        event: ConnectionDiagnosticEvent,
        route: DiagnosticEntryRoute,
        durationMillis: Long? = null,
    ): String = buildString {
        append("elapsed_since_boot_ms=").append(elapsedSinceBootMs.coerceAtLeast(0))
        append(" event=").append(event.name)
        append(" entry=").append(route.name)
        if (durationMillis != null) append(" duration_ms=").append(durationMillis.coerceIn(0, MAX_DURATION_MS))
    }

    /** Ignore partial records and never copy any fields outside this fixed schema into a share. */
    fun retainedRecords(lines: Sequence<String>, maxRecords: Int): List<String> {
        val records = ArrayDeque<String>(maxRecords)
        for (line in lines) {
            if (!trusted.matches(line)) continue
            if (records.size == maxRecords) records.removeFirst()
            records.addLast(line)
        }
        return records.toList()
    }
}
