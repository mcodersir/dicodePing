package com.v2ray.ang.ui.main

import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map

/** Projection with no sharing job/cache: collection belongs to the visible tab. */
internal fun StateFlow<ServerGroupUiState>.serverCountChanges(): Flow<Int> =
    map { it.servers.size }.distinctUntilChanged()
