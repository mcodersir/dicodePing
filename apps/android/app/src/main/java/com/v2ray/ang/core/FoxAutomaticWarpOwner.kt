package com.v2ray.ang.core

import android.net.VpnService
import android.os.Process
import android.system.Os
import android.system.OsConstants
import org.json.JSONObject
import java.io.Closeable
import java.net.InetAddress

/** One connection owner. Only an explicitly configured serve request can call it. */
internal class FoxAutomaticWarpOwner internal constructor(
    private val approvedAuthorities: Set<String>,
    private val ownerPid: Int,
    private val ownerUid: Int,
    private val launch: (Int, String, String) -> Handoff,
) : Closeable {
    internal data class Handoff(val socketName: String, val close: Closeable)

    private val lock = Any()
    private var attempted = false
    private var closed = false
    private var handoff: Handoff? = null

    fun prepare(event: JSONObject): JSONObject {
        synchronized(lock) {
            if (closed || attempted) return refusal()
            attempted = true
        }
        try {
            if (event.opt("ok") != true || event.opt("event") != EVENT) return refusal()
            val pid = (event.opt("child_pid") as? Int)?.takeIf { it > 0 && it != ownerPid } ?: return refusal()
            val authority = event.opt("fox_authority") as? String ?: return refusal()
            if (authority !in approvedAuthorities) return refusal()
            val literal = event.opt("fox_literal") as? String ?: return refusal()
            if (literal.length !in 2..45 || literal.any { it !in "0123456789abcdef:." }) return refusal()

            val candidate = launch(pid, authority, literal)
            synchronized(lock) {
                if (!closed && SOCKET_NAME.matches(candidate.socketName)) {
                    handoff = candidate
                    return JSONObject().put("operation", OPERATION)
                        .put("ready", true).put("channel", "android-unix")
                        .put("socket_name", candidate.socketName)
                        .put("owner_pid", ownerPid).put("owner_uid", ownerUid)
                }
            }
            runCatching { candidate.close.close() }
        } catch (_: InterruptedException) {
            Thread.currentThread().interrupt()
        } catch (_: Exception) {
            // No provider exception, address, identity, or tokens enter the child reply.
        }
        return refusal()
    }

    override fun close() {
        val owned = synchronized(lock) {
            closed = true
            handoff.also { handoff = null }
        }
        runCatching { owned?.close?.close() }
    }

    companion object {
        const val EVENT = "owned_warp_open"
        private const val OPERATION = "owned_warp_handoff"
        private const val CLAIM_TIMEOUT_MS = 4_000L
        private val SOCKET_NAME = Regex("dicode-fox-stream-[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}")

        private fun refusal() = JSONObject().put("operation", OPERATION).put("ready", false)

        fun create(
            service: VpnService,
            pinnedBinarySha256: ByteArray,
            vettedEdge: InetAddress,
            approvedFoxAuthorities: Set<String>,
        ): FoxAutomaticWarpOwner {
            require(pinnedBinarySha256.size == 32 && approvedFoxAuthorities.isNotEmpty())
            val digest = pinnedBinarySha256.clone()
            return FoxAutomaticWarpOwner(approvedFoxAuthorities.toSet(), Process.myPid(), Process.myUid()) { pid, authority, literal ->
                // inet_pton only decodes numeric input and never uses a resolver, including on API 28.
                val family = if (':' in literal) OsConstants.AF_INET6 else OsConstants.AF_INET
                val endpoint = Os.inet_pton(family, literal) ?: error("Invalid Fox destination")
                val provider = FoxOwnedProviderProcess.start(service, digest, vettedEdge, authority, endpoint)
                val bridge = try {
                    FoxOwnedProviderUnixBridge(provider)
                } catch (failure: Exception) {
                    provider.close()
                    throw failure
                }
                try {
                    bridge.authorizeAndRun(pid, CLAIM_TIMEOUT_MS)
                    Handoff(bridge.socketName(), bridge)
                } catch (failure: Exception) {
                    bridge.close()
                    throw failure
                }
            }
        }
    }
}
