package com.v2ray.ang.ui.main

import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.dto.entities.ServersCache
import com.v2ray.ang.enums.EConfigType
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

@OptIn(ExperimentalCoroutinesApi::class)
class GroupServerCountTest {
    @Test fun oneThousandLatencyChangesEmitOnlyOneTabCountButActualListChangesPropagate() = runTest {
        val first = ServersCache("first", ProfileItem.create(EConfigType.VLESS))
        val second = ServersCache("second", ProfileItem.create(EConfigType.VMESS))
        val state = MutableStateFlow(ServerGroupUiState(servers = listOf(first)))
        val counts = mutableListOf<Int>()
        val job = backgroundScope.launch(UnconfinedTestDispatcher(testScheduler)) {
            state.serverCountChanges().collect { counts.add(it) }
        }
        repeat(1_000) { delay -> state.value = state.value.copy(servers = listOf(first.copy(testDelayMillis = delay + 1L))) }
        assertEquals(listOf(1), counts)
        assertEquals(1_000L, state.value.servers.single().testDelayMillis)
        state.value = state.value.copy(servers = listOf(first, second))
        state.value = state.value.copy(servers = emptyList())
        assertEquals(listOf(1, 2, 0), counts)
        job.cancel()
    }
}
