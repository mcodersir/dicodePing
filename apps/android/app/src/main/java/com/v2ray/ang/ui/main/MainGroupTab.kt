package com.v2ray.ang.ui.main

import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.PrimaryScrollableTabRow
import androidx.compose.material3.Tab
import androidx.compose.material3.TabRowDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.dto.GroupMapItem
import kotlinx.coroutines.flow.StateFlow

@Composable
fun GroupTabBar(
    groups: List<GroupMapItem>,
    selectedTabIndex: Int,
    mainViewModel: MainViewModel,
    onTabClick: (Int) -> Unit,
    modifier: Modifier = Modifier
) {
    if (groups.isEmpty()) return
    val glass = LocalGlassAppearance.current
    val rail = if (glass) Modifier.padding(horizontal = 8.dp, vertical = 4.dp)
        .glassPanel(blurBackdrop = true) else Modifier
    PrimaryScrollableTabRow(
        selectedTabIndex = selectedTabIndex.coerceIn(0, groups.lastIndex),
        modifier = modifier.fillMaxWidth().then(rail),
        containerColor = if (glass) Color.Transparent else MaterialTheme.colorScheme.surface.copy(alpha = 0.95f),
        contentColor = MaterialTheme.colorScheme.onSurface,
        edgePadding = if (glass) 8.dp else 16.dp,
        minTabWidth = 56.dp,
        indicator = {
            TabRowDefaults.PrimaryIndicator(
                modifier = Modifier
                    .tabIndicatorOffset(
                        selectedTabIndex = selectedTabIndex.coerceIn(0, groups.lastIndex),
                        matchContentSize = true
                    )
                    .clip(RoundedCornerShape(18.dp)),
                width = Dp.Unspecified,
                color = MaterialTheme.colorScheme.secondary
            )
        },
        divider = {}
    ) {
        groups.forEachIndexed { index, group ->
            GroupTabItem(
                group = group,
                selected = index == selectedTabIndex,
                groupStateProvider = { mainViewModel.serverGroupState(group.id) },
                onClick = { onTabClick(index) }
            )
        }
    }
}

@Composable
private fun GroupTabItem(
    group: GroupMapItem,
    selected: Boolean,
    groupStateProvider: () -> StateFlow<ServerGroupUiState>,
    onClick: () -> Unit
) {
    val groupState = remember(group.id) { groupStateProvider() }
    // Tabs display only a count. Do not retain/collect a second full profile list or
    // trigger tab recompositions when only ping, speed, or country metadata changes.
    val countFlow = remember(groupState) { groupState.serverCountChanges() }
    val count by countFlow.collectAsStateWithLifecycle(initialValue = groupState.value.servers.size)
    val glass = LocalGlassAppearance.current
    val colors = MaterialTheme.colorScheme
    Tab(
        modifier = Modifier.remoteFocus(),
        selected = selected,
        onClick = onClick,
        text = {
            val text = if (group.id.isEmpty()) {
                group.remarks
            } else {
                "${group.remarks} ($count)"
            }
            Text(
                text = text,
                color = if (!glass) Color.Unspecified else if (selected) colors.onSurface else colors.onSurfaceVariant,
                maxLines = 1,
                softWrap = false,
                overflow = TextOverflow.Ellipsis
            )
        }
    )
}
