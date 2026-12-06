package com.v2ray.ang.core

/**
 * Pure, caller-serialized recovery policy. Clock values are elapsed monotonic milliseconds.
 * This object starts no jobs, resolves no addresses and does not open, swap or restore a tunnel.
 */
internal class ManagedReconnectPolicy {
    /** Opaque IDs from trusted local stores only, never URLs, tokens, SSIDs, or raw configuration. */
    @JvmInline value class LocalId(val value: String) {
        init { require(value.matches(Regex("[A-Za-z0-9_-]{1,64}"))) }
    }

    data class Target(val profile: LocalId, val snapshot: LocalId? = null)
    data class Options(
        val automaticReconnect: Boolean = false,
        val allowFailover: Boolean = false,
        val primary: Target,
        val approvedFallbacks: List<Target> = emptyList(),
        val lastKnownGood: Target? = null,
        val maxAttempts: Int = 3,
    ) {
        init {
            require(maxAttempts in 1..3 && approvedFallbacks.size <= 8)
            require(approvedFallbacks.distinct().size == approvedFallbacks.size)
        }
    }

    enum class Carrier { Unknown, Offline, Online }
    enum class Signal { TunnelHealthy, TunnelLostConfirmed, CarrierOffline, CarrierOnline, CarrierUnknown }
    enum class Result {
        TunnelVerified, RetryableTransport, NoCarrier, Credentials, Certificate, Verification, Quota,
        InvalidConfiguration, UnknownFailure,
    }
    enum class Why {
        ResumePrimary, TryKnownGood, TryApprovedFallback, Disabled, CarrierUnavailable,
        WaitingForBackoff, AwaitingTunnelLoss, InFlight, Verified, FailedTransport,
        AuthenticationStopped, ConfigurationStopped, UnclassifiedStopped, Exhausted, UserStopped, Stale,
    }

    class Ticket internal constructor(
        val generation: Long,
        val number: Int,
        val target: Target,
        val why: Why,
    )
    data class Timeline(val generation: Long, val elapsedMs: Long, val attempts: Int, val reason: Why)
    data class Status(val reason: Why, val dueElapsedMs: Long? = null, val cancel: Ticket? = null)

    private data class Session(
        val generation: Long,
        val options: Options,
        var carrier: Carrier,
        var lastTime: Long,
        var attempts: Int = 0,
        var lost: Boolean = false,
        var stopped: Boolean = false,
        var terminal: Why? = null,
        var due: Long? = null,
        var inFlight: Ticket? = null,
    )

    private var session: Session? = null
    private val history = ArrayDeque<Timeline>()

    /** Begin only for a newly user-started, already verified managed tunnel generation. */
    fun begin(generation: Long, opts: Options, carrier: Carrier, now: Long): Status {
        val previous = session
        if (generation < 0L || now < 0L || previous != null &&
            (generation <= previous.generation || now < previous.lastTime)) return Status(Why.Stale)
        val next = Session(generation, opts.copy(approvedFallbacks = opts.approvedFallbacks.toList()), carrier, now)
        session = next
        val reason = if (opts.automaticReconnect) Why.AwaitingTunnelLoss else Why.Disabled
        return mark(next, reason, cancel = previous?.inFlight)
    }

    fun signal(generation: Long, signal: Signal, now: Long): Status {
        val s = matching(generation, now) ?: return Status(Why.Stale)
        if (s.stopped) return Status(Why.UserStopped)
        s.terminal?.let { return Status(it) }
        when (signal) {
            Signal.CarrierOffline, Signal.CarrierUnknown -> {
                s.carrier = if (signal == Signal.CarrierOffline) Carrier.Offline else Carrier.Unknown
                val abandoned = revoke(s)
                return mark(s, Why.CarrierUnavailable, abandoned)
            }
            Signal.CarrierOnline -> s.carrier = Carrier.Online
            Signal.TunnelHealthy -> {
                val abandoned = revoke(s)
                s.lost = false
                return mark(s, Why.Verified, abandoned)
            }
            Signal.TunnelLostConfirmed -> s.lost = true
        }
        return schedule(s)
    }

    /** No retry after stop, no starts from a stale generation, and one ticket per attempt. */
    fun claimDue(generation: Long, now: Long): Ticket? {
        val s = matching(generation, now) ?: return null
        if (s.stopped || s.terminal != null || s.carrier != Carrier.Online || !s.lost || s.inFlight != null) return null
        val due = s.due ?: return null
        if (now < due || s.attempts >= s.options.maxAttempts) return null
        val (target, reason) = targetFor(s)
        s.attempts++
        s.due = null
        return Ticket(s.generation, s.attempts, target, reason).also { ticket ->
            s.inFlight = ticket
            mark(s, reason)
        }
    }

    fun finished(ticket: Ticket, result: Result, now: Long): Status {
        val s = session ?: return Status(Why.Stale)
        if (s.inFlight !== ticket || matching(ticket.generation, now) == null || s.stopped) return Status(Why.Stale)
        s.inFlight = null
        return when (result) {
            Result.TunnelVerified -> {
                s.lost = false
                mark(s, Why.Verified)
            }
            Result.RetryableTransport -> {
                mark(s, Why.FailedTransport)
                schedule(s)
            }
            Result.NoCarrier -> {
                s.carrier = Carrier.Offline
                mark(s, Why.CarrierUnavailable)
            }
            Result.Credentials, Result.Certificate, Result.Verification, Result.Quota -> stopFor(s, Why.AuthenticationStopped)
            Result.InvalidConfiguration -> stopFor(s, Why.ConfigurationStopped)
            Result.UnknownFailure -> stopFor(s, Why.UnclassifiedStopped)
        }
    }

    fun userStop(generation: Long, now: Long): Status {
        val s = matching(generation, now) ?: return Status(Why.Stale)
        if (s.stopped) return Status(Why.UserStopped)
        s.stopped = true
        return mark(s, Why.UserStopped, revoke(s))
    }

    /** Bounded, reason-only history; no target or network data. Snapshot remains caller-private. */
    fun decisionHistory(): List<Timeline> = history.toList()

    private fun matching(generation: Long, now: Long): Session? {
        val s = session ?: return null
        if (generation != s.generation || now < s.lastTime) return null
        s.lastTime = now
        return s
    }

    private fun targetFor(s: Session): Pair<Target, Why> {
        val options = s.options
        if (s.attempts == 0 || !options.allowFailover) return options.primary to Why.ResumePrimary
        val fallbacks = options.approvedFallbacks.filter { it != options.primary }
        val knownGood = options.lastKnownGood?.takeIf { it in fallbacks }
        val candidates = if (knownGood == null) fallbacks else listOf(knownGood) + fallbacks.filter { it != knownGood }
        val target = candidates.getOrNull(s.attempts - 1) ?: return options.primary to Why.ResumePrimary
        return target to if (target == knownGood) Why.TryKnownGood else Why.TryApprovedFallback
    }

    private fun schedule(s: Session): Status {
        if (!s.options.automaticReconnect) return Status(Why.Disabled)
        if (!s.lost) return Status(Why.AwaitingTunnelLoss)
        if (s.carrier != Carrier.Online) return Status(Why.CarrierUnavailable)
        if (s.inFlight != null) return Status(Why.InFlight)
        if (s.attempts >= s.options.maxAttempts) return stopFor(s, Why.Exhausted)
        s.due?.let { return Status(Why.WaitingForBackoff, it) }
        // Window is per user-started tunnel generation, not reset by cyclic network flaps.
        val backoff = (1000L shl s.attempts)
        s.due = if (s.lastTime > Long.MAX_VALUE - backoff) Long.MAX_VALUE else s.lastTime + backoff
        return mark(s, Why.WaitingForBackoff)
    }

    private fun stopFor(s: Session, reason: Why): Status {
        s.terminal = reason
        return mark(s, reason, revoke(s))
    }

    private fun revoke(s: Session): Ticket? {
        s.due = null
        return s.inFlight.also { s.inFlight = null }
    }

    private fun mark(s: Session, reason: Why, cancel: Ticket? = null): Status {
        if (history.size == 100) history.removeFirst()
        history.addLast(Timeline(s.generation, s.lastTime, s.attempts, reason))
        return Status(reason, s.due, cancel)
    }
}
