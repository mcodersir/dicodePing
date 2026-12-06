package com.v2ray.ang.core

import com.v2ray.ang.service.AppliedVpnSplitTunnel
import com.v2ray.ang.service.VpnSplitMode
import java.util.UUID

/** Small versioned IPC envelope. Fixed allowlisted enum tokens only; never profile IDs or config. */
internal object AndroidModuleStatus514 {
    private val moduleIds = listOf("ad_block", "anti_tracking", "udp_443_block", "connection_route_check")
    private const val Header = "DMR3"
    private const val SplitHeader = "DMR4"
    private const val MaxApps = 50_000
    private const val MaxChars = 768

    const val MaxChecks = 6
    const val MaxResponseMs = ModuleCatalogData514.HealthTimeoutSeconds * 1_000L

    enum class CheckResult { Passed, NoResult, Failed }
    data class Check(val result: CheckResult, val responseMs: Long? = null) {
        init {
            require(if (result == CheckResult.Passed) responseMs != null && responseMs in 1..MaxResponseMs
                else responseMs == null)
        }
    }

    data class Snapshot(
        val states: List<AndroidModuleLifecycle514.State>,
        val recentChecks: List<Check>,
        val newestIsCurrent: Boolean = false,
        val splitTunnel: AppliedVpnSplitTunnel? = null,
    ) {
        init {
            require(!newestIsCurrent || recentChecks.isNotEmpty())
            require(splitTunnel == null || validSplitTunnel(splitTunnel))
        }
    }

    fun validSplitTunnel(split: AppliedVpnSplitTunnel): Boolean =
        split.mode != VpnSplitMode.Disabled && split.appliedApps in 1..MaxApps &&
            split.unavailableApps in 0..(MaxApps - split.appliedApps) &&
            (split.mode == VpnSplitMode.AllowSelected || split.unavailableApps == 0)

    fun nonce(value: String): Boolean =
        value.length == 36 && runCatching { UUID.fromString(value).toString() == value }.getOrDefault(false)

    fun encode(snapshot: Snapshot): String {
        require(snapshot.states.map { it.moduleId } == moduleIds && snapshot.recentChecks.size <= MaxChecks)
        return buildString {
            appendLine(if (snapshot.splitTunnel == null) Header else SplitHeader)
            for (row in snapshot.states) {
                val desired = when (row.desired) {
                    true -> "1"
                    false -> "0"
                    null -> "-"
                }
                appendLine(listOf(row.moduleId, row.phase.name, row.reason.name, if (row.effective) "1" else "0", desired)
                    .joinToString(","))
            }
            append(snapshot.recentChecks.size).append(',').append(if (snapshot.newestIsCurrent) '1' else '0')
            snapshot.splitTunnel?.let { split ->
                append(',').append(split.mode.name).append(',').append(split.appliedApps).append(',').append(split.unavailableApps)
            }
            for (check in snapshot.recentChecks) {
                append('\n')
                append(check.result.name)
                check.responseMs?.let { append(',').append(it) }
            }
        }.also { require(it.length <= MaxChars) }
    }

    fun decode(encoded: String): Snapshot? {
        if (encoded.length !in 1..MaxChars) return null
        return runCatching {
            val lines = encoded.split('\n')
            val fixedSize = moduleIds.size + 2
            require(lines.size in fixedSize..(fixedSize + MaxChecks))
            val count = (lines.size - fixedSize).toString()
            var splitTunnel: AppliedVpnSplitTunnel? = null
            val newestIsCurrent = when (lines[0]) {
                Header, SplitHeader -> {
                    val history = lines[fixedSize - 1].split(',')
                    val withSplit = lines[0] == SplitHeader
                    require(history.size == (if (withSplit) 5 else 2) && history[0] == count)
                    if (withSplit) {
                        splitTunnel = AppliedVpnSplitTunnel(
                            VpnSplitMode.valueOf(history[2]), canonicalInt(history[3]), canonicalInt(history[4]),
                        )
                    }
                    bit(history[1])
                }
                // During process replacement, an old receipt cannot prove the current owner.
                "DMR2" -> {
                    require(lines[fixedSize - 1] == count)
                    false
                }
                else -> throw IllegalArgumentException()
            }
            val rows = moduleIds.mapIndexed { i, expected ->
                val row = lines[i + 1].split(',')
                require(row.size == 5 && row[0] == expected)
                AndroidModuleLifecycle514.State(
                    expected, AndroidModuleLifecycle514.Phase.valueOf(row[1]),
                    AndroidModuleLifecycle514.Reason.valueOf(row[2]), bit(row[3]),
                    if (row[4] == "-") null else bit(row[4]),
                )
            }
            val checks = lines.drop(fixedSize).map { line ->
                val row = line.split(',')
                val result = CheckResult.valueOf(row[0])
                when (result) {
                    CheckResult.Passed -> {
                        require(row.size == 2)
                        val ms = row[1].toLong()
                        require(row[1] == ms.toString())
                        Check(result, ms)
                    }
                    CheckResult.NoResult, CheckResult.Failed -> {
                        require(row.size == 1)
                        Check(result)
                    }
                }
            }
            Snapshot(rows, checks, newestIsCurrent, splitTunnel)
        }.getOrNull()
    }

    private fun canonicalInt(value: String): Int = value.toInt().also { require(it.toString() == value) }

    private fun bit(value: String): Boolean = when (value) {
        "0" -> false
        "1" -> true
        else -> throw IllegalArgumentException()
    }
}
