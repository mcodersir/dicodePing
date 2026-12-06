package com.v2ray.ang.core

import com.v2ray.ang.core.ModuleJsonStructure514.Core
import com.v2ray.ang.core.ModuleJsonStructure514.Reason
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import java.util.concurrent.atomic.AtomicBoolean

/** Single-flight around the bounded local parser. No route, saved profile or history is read. */
internal class AndroidOfflineConfigAction514(
    private val catalog: () -> AndroidModuleCatalogPolicy514 =
        { AndroidModuleCatalogPolicy514.current },
    private val dispatcher: CoroutineDispatcher = Dispatchers.Default,
    private val parse: (String, Core) -> Reason = ModuleJsonStructure514::check,
) {
    sealed interface Result {
        data class Checked(val reason: Reason) : Result
        data object Busy : Result
        data object Unavailable : Result
    }

    private val running = AtomicBoolean()

    /** Called only by the explicit Check button; no queue, retention, or background scheduling. */
    suspend fun check(text: String, core: Core): Result {
        currentCoroutineContext().ensureActive()
        if (!running.compareAndSet(false, true)) return Result.Busy
        return try {
            withContext(dispatcher) {
                val context = currentCoroutineContext()
                context.ensureActive()
                if (!catalog().supportsOfflineConfigCheck()) return@withContext Result.Unavailable
                context.ensureActive()
                val reason = parse(text, core)
                context.ensureActive()
                Result.Checked(reason)
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (_: RuntimeException) {
            Result.Unavailable
        } finally {
            // Cancellation never lets another check start while parser work is still in flight.
            running.set(false)
        }
    }

    companion object {
        val shared by lazy { AndroidOfflineConfigAction514() }
    }
}
