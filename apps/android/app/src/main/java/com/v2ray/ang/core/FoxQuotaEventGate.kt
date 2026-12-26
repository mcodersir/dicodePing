package com.v2ray.ang.core

/** Keep changes immediate and periodically reconcile identical provider snapshots. */
internal class FoxQuotaEventGate {
    private var lastApplied: String? = null
    private var lastAppliedAt = 0L
    private var retryRequired = false

    fun shouldApply(snapshot: String, nowMs: Long): Boolean =
        retryRequired || lastApplied != snapshot || nowMs < lastAppliedAt || nowMs - lastAppliedAt >= RECONCILE_INTERVAL_MS

    /** Null skips this event; true forces subscription persistence (new event or prior failure). */
    fun begin(snapshot: String, nowMs: Long): Boolean? {
        if (!shouldApply(snapshot, nowMs)) return null
        val forceSubscription = retryRequired || lastApplied != snapshot
        retryRequired = true
        return forceSubscription
    }

    // Called only after the encrypted vault and subscription update returned successfully.
    fun applied(snapshot: String, nowMs: Long) {
        lastApplied = snapshot
        lastAppliedAt = nowMs
        retryRequired = false
    }

    companion object {
        const val RECONCILE_INTERVAL_MS = 5 * 60_000L
    }
}
