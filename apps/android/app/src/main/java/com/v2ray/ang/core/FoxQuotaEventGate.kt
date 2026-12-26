package com.v2ray.ang.core

/** Keep changes immediate and periodically reconcile identical provider snapshots. */
internal class FoxQuotaEventGate {
    private var lastApplied: String? = null
    private var lastAppliedAt = 0L

    fun shouldApply(snapshot: String, nowMs: Long): Boolean =
        lastApplied != snapshot || nowMs < lastAppliedAt || nowMs - lastAppliedAt >= RECONCILE_INTERVAL_MS

    // Called only after the encrypted vault and subscription update returned successfully.
    fun applied(snapshot: String, nowMs: Long) {
        lastApplied = snapshot
        lastAppliedAt = nowMs
    }

    companion object {
        const val RECONCILE_INTERVAL_MS = 5 * 60_000L
    }
}
