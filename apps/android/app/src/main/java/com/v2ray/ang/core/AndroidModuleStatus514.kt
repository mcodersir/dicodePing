package com.v2ray.ang.core

import java.util.UUID

/** Small versioned IPC envelope. Fixed allowlisted enum tokens only; never profile IDs or config. */
internal object AndroidModuleStatus514 {
    private val moduleIds = listOf("ad_block", "anti_tracking", "udp_443_block", "connection_route_check")
    private const val Header = "DMR1"
    private const val MaxChars = 768

    data class Snapshot(val states: List<AndroidModuleLifecycle514.State>, val stats: AndroidModuleLifecycle514.Statistics)

    fun nonce(value: String): Boolean =
        value.length == 36 && runCatching { UUID.fromString(value).toString() == value }.getOrDefault(false)

    fun encode(snapshot: Snapshot): String {
        require(snapshot.states.map { it.moduleId } == moduleIds)
        return buildString {
            appendLine(Header)
            for (row in snapshot.states) {
                val desired = when (row.desired) {
                    true -> "1"
                    false -> "0"
                    null -> "-"
                }
                appendLine(listOf(row.moduleId, row.phase.name, row.reason.name, if (row.effective) "1" else "0", desired)
                    .joinToString(","))
            }
            with(snapshot.stats) {
                append(listOf(completed, failed, cancelled, throttled, successfulMeanMs ?: -1).joinToString(","))
            }
        }.also { require(it.length <= MaxChars) }
    }

    fun decode(encoded: String): Snapshot? {
        if (encoded.length !in 1..MaxChars) return null
        return runCatching {
            val lines = encoded.split('\n')
            require(lines.size == moduleIds.size + 2 && lines[0] == Header)
            val rows = moduleIds.mapIndexed { i, expected ->
                val row = lines[i + 1].split(',')
                require(row.size == 5 && row[0] == expected)
                AndroidModuleLifecycle514.State(
                    expected, AndroidModuleLifecycle514.Phase.valueOf(row[1]),
                    AndroidModuleLifecycle514.Reason.valueOf(row[2]), bit(row[3]),
                    if (row[4] == "-") null else bit(row[4]),
                )
            }
            val limits = ModuleCatalogData514.DecisionHistoryMax
            val parts = lines.last().split(',')
            require(parts.size == 5)
            val counts = parts.take(4).map { it.toInt().also { n -> require(n in 0..limits) } }
            require(counts.sum() <= limits)
            val millis = parts.last().toLong().also {
                require(it in -1L..(ModuleCatalogData514.HealthTimeoutSeconds * 1_000L))
            }
            Snapshot(rows, AndroidModuleLifecycle514.Statistics(
                counts[0], counts[1], counts[2], counts[3], millis.takeIf { it >= 0L },
            ))
        }.getOrNull()
    }

    private fun bit(value: String): Boolean = when (value) {
        "0" -> false
        "1" -> true
        else -> throw IllegalArgumentException()
    }
}
