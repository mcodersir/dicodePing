package com.v2ray.ang.core

import com.google.gson.JsonArray
import com.google.gson.JsonParser
import com.v2ray.ang.core.AndroidOfflineConfigAction514.Result
import com.v2ray.ang.core.ModuleJsonStructure514.Core
import com.v2ray.ang.core.ModuleJsonStructure514.Reason
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

class AndroidOfflineConfigAction514Test {
    private val sample = """{"outbounds":[{"protocol":"freedom","tag":"synthetic"}]}"""

    @Test fun currentCatalogAdmitsOnlyExplicitBoundedStructureCheck() = runBlocking {
        val gate = AndroidOfflineConfigAction514()
        assertTrue(AndroidModuleCatalogPolicy514.current.supportsOfflineConfigCheck())
        assertEquals(Result.Checked(Reason.Passed), gate.check(sample, Core.Xray))
        assertEquals(Result.Checked(Reason.OutboundKind), gate.check(sample, Core.SingBox))
        assertEquals(Result.Checked(Reason.TooLarge), gate.check(" ".repeat(ModuleJsonStructure514.MaxBytes + 1), Core.Xray))
    }

    @Test fun missingOrCorruptMetadataNeverInvokesParser() = runBlocking {
        val variants: List<() -> AndroidModuleCatalogPolicy514> = listOf(
            { AndroidModuleCatalogPolicy514.fromJson("invalid-json") },
            { AndroidModuleCatalogPolicy514.fromJson("""{"schema_version":1,"modules":[]}""") },
            { modify { it.remove("activation") } },
            { modify { it.addProperty("activation", "automatic") } },
            { modify { it.addProperty("effect", "route") } },
            { modify { it.addProperty("lifecycle", "eager") } },
            { modify { it.addProperty("reconnect", "next_connection") } },
            { modify { it.getAsJsonArray("permissions").add("network") } },
            { modify { it.getAsJsonArray("dependencies").add("ad_block") } },
            { modify { it.getAsJsonArray("support").first().asJsonObject.add("platform", JsonArray()) } },
            { modify { it.getAsJsonArray("support").first().asJsonObject.getAsJsonArray("capabilities").remove(1) } },
            { modify { it.getAsJsonArray("support").add(it.getAsJsonArray("support").first().deepCopy()) } },
        )
        var invoked = false
        for (provider in variants) {
            val gate = AndroidOfflineConfigAction514(provider, parse = { _, _ -> invoked = true; Reason.Passed })
            assertEquals(Result.Unavailable, gate.check(sample, Core.Xray))
        }
        assertFalse(invoked)
    }

    @Test fun cancellationDiscardsResultAndLeaseEndsOnlyAfterParserReturns() = runBlocking {
        Executors.newSingleThreadExecutor().asCoroutineDispatcher().use { dispatcher ->
            val begun = CompletableDeferred<Unit>()
            val leave = CountDownLatch(1)
            val calls = AtomicInteger()
            val gate = AndroidOfflineConfigAction514(dispatcher = dispatcher, parse = { _, _ ->
                if (calls.incrementAndGet() == 1) {
                    begun.complete(Unit)
                    check(leave.await(6, TimeUnit.SECONDS))
                }
                Reason.Passed
            })
            var published = false
            val first = launch {
                gate.check(sample, Core.Xray)
                published = true
            }
            try {
                withTimeout(5_000) { begun.await() }
                assertEquals(Result.Busy, gate.check(sample, Core.Xray))
                first.cancel()
                assertEquals(Result.Busy, gate.check(sample, Core.Xray))
            } finally {
                leave.countDown()
                first.join()
            }
            assertFalse(published)
            assertEquals(Result.Checked(Reason.Passed), gate.check(sample, Core.Xray))
            assertEquals(2, calls.get())
        }
    }

    @Test fun parserFailureReleasesLeaseAndReturnsNoExceptionText() = runBlocking {
        var first = true
        val gate = AndroidOfflineConfigAction514(parse = { _, _ ->
            if (first) { first = false; error("private-test-marker") }
            Reason.Passed
        })
        assertEquals(Result.Unavailable, gate.check(sample, Core.Xray))
        assertEquals(Result.Checked(Reason.Passed), gate.check(sample, Core.Xray))
    }

    private fun modify(block: (com.google.gson.JsonObject) -> Unit): AndroidModuleCatalogPolicy514 {
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val row = root.getAsJsonArray("modules").first { it.asJsonObject.get("id").asString == "config_validator" }
        block(row.asJsonObject)
        return AndroidModuleCatalogPolicy514.fromJson(root.toString())
    }
}
