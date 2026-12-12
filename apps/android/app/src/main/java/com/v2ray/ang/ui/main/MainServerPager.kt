package com.v2ray.ang.ui.main

import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.collectIsDraggedAsState
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.sizeIn
import androidx.compose.foundation.layout.width
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.itemsIndexed
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.pager.PagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.LocalContentColor
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineBreak
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.dto.LocateTarget
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.ui.compose.ItemDivider
import com.v2ray.ang.ui.compose.ReorderableGridItem
import com.v2ray.ang.ui.compose.ReorderableListItem
import com.v2ray.ang.ui.compose.colorPing
import com.v2ray.ang.ui.compose.colorPingRed
import com.v2ray.ang.ui.compose.verticalScrollbar
import sh.calvin.reorderable.ReorderableItem
import sh.calvin.reorderable.rememberReorderableLazyGridState
import sh.calvin.reorderable.rememberReorderableLazyListState
import kotlinx.coroutines.launch
import kotlin.math.abs

@Composable
fun GroupPagerPage(
    groupId: String,
    mainViewModel: MainViewModel,
    selectedGuid: String?,
    locateTarget: LocateTarget?,
    doubleColumnDisplay: Boolean,
    searchQuery: String,
    lazyListStates: MutableMap<String, LazyListState>,
    lazyGridStates: MutableMap<String, LazyGridState>,
    onSelectServer: (String) -> Unit,
    onEditServer: (String, ProfileItem) -> Unit,
    onShareServer: (String, ProfileItem) -> Unit,
    onMoreServer: (String, ProfileItem) -> Unit,
    onRemoveServer: (String, String) -> Unit,
    contentPadding: PaddingValues
) {
    val groupStateFlow = remember(groupId) {
        mainViewModel.serverGroupState(groupId)
    }
    val groupState by groupStateFlow.collectAsStateWithLifecycle()
    val mainState by mainViewModel.uiState.collectAsStateWithLifecycle()
    var ranking by rememberSaveable(groupId) { mutableStateOf(ProfileRanking.Default) }
    val scope = rememberCoroutineScope()
    val ranked = remember(groupState.rows, ranking) {
        rankProfiles(groupState.rows, ranking, ServerRowUiModel::testDelayMillis, ServerRowUiModel::downloadMbps)
    }
    val canReorder = ranking == ProfileRanking.Default && groupId.isNotEmpty() && searchQuery.isEmpty()
    val actions = remember(
        onSelectServer,
        onEditServer,
        onShareServer,
        onMoreServer,
        onRemoveServer,
    ) {
        ServerRowActions(
            select = onSelectServer,
            edit = onEditServer,
            share = onShareServer,
            more = onMoreServer,
            remove = onRemoveServer,
        )
    }
    val subscription = mainViewModel.getSubscriptions().firstOrNull { it.guid == groupId }?.subscription
    val quota = subscription?.let { profileQuota(it.totalBytes, it.uploadBytes, it.downloadBytes) }
    val glass = LocalGlassAppearance.current
    val colors = MaterialTheme.colorScheme
    Column(Modifier.fillMaxSize()) {
        if (subscription != null && quota != null) {
            val summary = Modifier.fillMaxWidth().padding(horizontal = if (glass) 8.dp else 12.dp, vertical = 6.dp)
            val summaryContent: @Composable () -> Unit = {
                Column(Modifier.padding(14.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    Text(subscription.remarks, style = MaterialTheme.typography.titleSmall)
                    Text(
                        stringResource(R.string.fox_subscription_usage, quota.usedGigabytes, quota.remainingGigabytes),
                        style = MaterialTheme.typography.bodyMedium,
                    )
                    androidx.compose.material3.LinearProgressIndicator(
                        progress = { quota.fraction },
                        modifier = Modifier.fillMaxWidth(),
                        strokeCap = androidx.compose.ui.graphics.StrokeCap.Round,
                    )
                }
            }
            if (glass) {
                Box(summary.glassPanel()) {
                    CompositionLocalProvider(LocalContentColor provides colors.onSurface, content = summaryContent)
                }
            } else {
                androidx.compose.material3.OutlinedCard(summary, shape = MaterialTheme.shapes.large) { summaryContent() }
            }
        }
        if (groupState.rows.isNotEmpty()) {
            ProfileRankingControls(
                ranking = ranking,
                hasLatency = groupState.rows.any { it.testDelayMillis > 0L },
                hasSpeed = groupState.rows.any { it.downloadMbps.validDownloadSpeed() != null },
                onChange = { next ->
                    ranking = if (ranking == next) ProfileRanking.Default else next
                    scope.launch {
                        lazyListStates[groupId]?.scrollToItem(0)
                        lazyGridStates[groupId]?.scrollToItem(0)
                    }
                },
            )
        }
        BoxWithConstraints(Modifier.weight(1f)) {
            val fontScale = LocalDensity.current.fontScale
            val useDoubleColumn = shouldUseDoubleColumn(
                doubleColumnPref = doubleColumnDisplay,
                availableWidthDp = maxWidth.value,
                fontScale = fontScale,
            )
            ServerListPage(
                rows = ranked,
                selectedGuid = selectedGuid,
                locateTarget = locateTarget?.takeIf { it.groupId == groupId },
                canReorder = canReorder,
                doubleColumnDisplay = useDoubleColumn,
                groupId = groupId,
                lazyListStates = lazyListStates,
                lazyGridStates = lazyGridStates,
                actions = actions,
                onLocateHandled = { mainViewModel.onAction(MainAction.LocateHandled) },
                onMoveServer = { fromGuid, toGuid ->
                    mainViewModel.onAction(MainAction.MoveServer(groupId, fromGuid, toGuid))
                },
                contentPadding = contentPadding,
                followPingResults = mainState.isTesting && locateTarget == null && ranking != ProfileRanking.HighestSpeed,
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ProfileRankingControls(
    ranking: ProfileRanking,
    hasLatency: Boolean,
    hasSpeed: Boolean,
    onChange: (ProfileRanking) -> Unit,
) {
    val colors = MaterialTheme.colorScheme
    val chipColors = FilterChipDefaults.filterChipColors(
        labelColor = colors.onSurface,
        selectedContainerColor = colors.primaryContainer,
        selectedLabelColor = colors.onPrimaryContainer,
    )
    FlowRow(
        Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 2.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        FilterChip(
            selected = ranking == ProfileRanking.LowestLatency,
            enabled = hasLatency || ranking == ProfileRanking.LowestLatency,
            onClick = { onChange(ProfileRanking.LowestLatency) },
            label = { Text(stringResource(R.string.profile_sort_lowest_latency)) },
            modifier = Modifier.remoteFocus(),
            shape = CircleShape,
            colors = chipColors,
        )
        FilterChip(
            selected = ranking == ProfileRanking.HighestSpeed,
            enabled = hasSpeed || ranking == ProfileRanking.HighestSpeed,
            onClick = { onChange(ProfileRanking.HighestSpeed) },
            label = { Text(stringResource(R.string.profile_sort_highest_speed)) },
            modifier = Modifier.remoteFocus(),
            shape = CircleShape,
            colors = chipColors,
        )
    }
}

private class ServerRowActions(
    val select: (String) -> Unit,
    val edit: (String, ProfileItem) -> Unit,
    val share: (String, ProfileItem) -> Unit,
    val more: (String, ProfileItem) -> Unit,
    val remove: (String, String) -> Unit,
)

@Composable
private fun ServerListPage(
    rows: List<ServerRowUiModel>,
    selectedGuid: String?,
    locateTarget: LocateTarget?,
    canReorder: Boolean,
    doubleColumnDisplay: Boolean,
    groupId: String,
    lazyListStates: MutableMap<String, LazyListState>,
    lazyGridStates: MutableMap<String, LazyGridState>,
    actions: ServerRowActions,
    onLocateHandled: () -> Unit,
    onMoveServer: (fromGuid: String, toGuid: String) -> Unit,
    contentPadding: PaddingValues,
    followPingResults: Boolean = false,
) {
    val glass = LocalGlassAppearance.current
    if (doubleColumnDisplay) {
        val gridState = remember(groupId) {
            lazyGridStates.getOrPut(groupId) { LazyGridState() }
        }
        val reorderableGridState = if (canReorder) {
            rememberReorderableLazyGridState(gridState) { from, to ->
                // PattNG: by the keys of the rows, their guids, not by their positions.
                onMoveServer(from.key as? String ?: return@rememberReorderableLazyGridState, to.key as? String ?: return@rememberReorderableLazyGridState)
            }
        } else null

        FollowPingGridResults(followPingResults, rows.map { it.guid }, gridState)
        LocateTargetEffect(locateTarget, rows, gridState, onLocateHandled)

        LazyVerticalGrid(
            columns = GridCells.Fixed(2),
            state = gridState,
            modifier = Modifier
                .fillMaxSize()
                .verticalScrollbar(gridState),
            contentPadding = contentPadding
        ) {
            itemsIndexed(items = rows, key = { _, item -> item.guid }) { _, row ->
                val content: @Composable () -> Unit = {
                    ServerItemColumn(
                        row = row,
                        isSelected = row.guid == selectedGuid,
                        doubleColumnDisplay = true,
                        actions = actions
                    )
                }
                if (canReorder && reorderableGridState != null) {
                    ReorderableItem(
                        reorderableGridState,
                        key = row.guid
                    ) { isDragging ->
                        ReorderableGridItem(
                            scope = this,
                            isDragging = isDragging
                        ) { content() }
                    }
                } else {
                    content()
                }
            }
        }
    } else {
        val listState = remember(groupId) {
            lazyListStates.getOrPut(groupId) { LazyListState() }
        }
        val reorderableState = if (canReorder) {
            rememberReorderableLazyListState(listState) { from, to ->
                // PattNG: by the keys of the rows, their guids, not by their positions.
                onMoveServer(from.key as? String ?: return@rememberReorderableLazyListState, to.key as? String ?: return@rememberReorderableLazyListState)
            }
        } else null

        FollowPingListResults(followPingResults, rows.map { it.guid }, listState)
        LocateTargetEffect(locateTarget, rows, listState, onLocateHandled)

        LazyColumn(
            state = listState,
            modifier = Modifier
                .fillMaxSize()
                .verticalScrollbar(listState),
            contentPadding = contentPadding
        ) {
            itemsIndexed(items = rows, key = { _, item -> item.guid }) { _, row ->
                if (canReorder && reorderableState != null) {
                    ReorderableItem(
                        reorderableState,
                        key = row.guid
                    ) { isDragging ->
                        ReorderableListItem(
                            scope = this,
                            isDragging = isDragging
                        ) {
                            ServerItemRow(
                                row = row,
                                isSelected = row.guid == selectedGuid,
                                actions = actions
                            )
                        }
                        if (!glass) ItemDivider()
                    }
                } else {
                    ServerItemRow(
                        row = row,
                        isSelected = row.guid == selectedGuid,
                        actions = actions
                    )
                    if (!glass) ItemDivider()
                }
            }
        }
    }
}

@Composable
private fun LocateTargetEffect(
    target: LocateTarget?,
    rows: List<ServerRowUiModel>,
    state: LazyListState,
    onHandled: () -> Unit,
) {
    if (target == null) return
    LaunchedEffect(target, rows) {
        val index = rows.indexOfFirst { it.guid == target.serverGuid }
        if (index < 0) return@LaunchedEffect
        state.scrollToItem(index, -state.layoutInfo.viewportSize.height / 3)
        onHandled()
    }
}

@Composable
private fun LocateTargetEffect(
    target: LocateTarget?,
    rows: List<ServerRowUiModel>,
    state: LazyGridState,
    onHandled: () -> Unit,
) {
    if (target == null) return
    LaunchedEffect(target, rows) {
        val index = rows.indexOfFirst { it.guid == target.serverGuid }
        if (index < 0) return@LaunchedEffect
        state.scrollToItem(index, -state.layoutInfo.viewportSize.height / 3)
        onHandled()
    }
}

@Composable
private fun ServerItemRow(
    row: ServerRowUiModel,
    isSelected: Boolean,
    actions: ServerRowActions
) {
    ServerListItem(
        row = row,
        isSelected = isSelected,
        doubleColumnDisplay = false,
        actions = actions
    )
}

@Composable
private fun ServerItemColumn(
    row: ServerRowUiModel,
    isSelected: Boolean,
    doubleColumnDisplay: Boolean,
    actions: ServerRowActions
) {
    Column {
        ServerListItem(
            row = row,
            isSelected = isSelected,
            doubleColumnDisplay = doubleColumnDisplay,
            actions = actions
        )
        if (!LocalGlassAppearance.current) ItemDivider()
    }
}

@Composable
private fun ServerListItem(
    row: ServerRowUiModel,
    isSelected: Boolean,
    doubleColumnDisplay: Boolean,
    actions: ServerRowActions
) {
    val testResult = if (row.testDelayMillis == 0L) {
        ""
    } else {
        stringResource(R.string.server_test_delay_value, row.testDelayMillis)
    }
    val glass = LocalGlassAppearance.current
    val colors = MaterialTheme.colorScheme
    val rowForeground = if (glass && isSelected) colors.onPrimaryContainer else colors.onSurface
    val panel = if (glass) Modifier.padding(horizontal = 8.dp, vertical = 4.dp).glassPanel(isSelected)
        else Modifier
    val selectedStateDescription = if (isSelected) {
        stringResource(R.string.acc_selected_server)
    } else {
        null
    }
    BoxWithConstraints(
        modifier = Modifier
            .fillMaxWidth()
            .then(panel)
            .semantics {
                if (selectedStateDescription != null) {
                    stateDescription = selectedStateDescription
                }
            }
            .remoteFocus()
            .clickable { actions.select(row.guid) }
    ) {
        val fontScale = LocalDensity.current.fontScale
        val compactActions = shouldStackServerActions(maxWidth.value, fontScale)
        val remarkMaxLines = if (fontScale >= 1.20f) 4 else 2
        if (isSelected) {
            Box(
                Modifier
                    .align(Alignment.CenterStart)
                    .padding(start = 6.dp, top = 12.dp, bottom = 12.dp)
                    .width(4.dp)
                    .height(28.dp)
                    .background(MaterialTheme.colorScheme.primary, androidx.compose.foundation.shape.RoundedCornerShape(4.dp))
            )
        }

        Column(
            Modifier
                .fillMaxWidth()
                .padding(start = 16.dp, end = 12.dp, top = 12.dp, bottom = 12.dp)
        ) {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                Text(
                    row.remarks,
                    Modifier.weight(1f),
                    color = rowForeground,
                    style = MaterialTheme.typography.bodyLarge.copy(lineBreak = LineBreak.Paragraph),
                    maxLines = remarkMaxLines,
                    overflow = TextOverflow.Ellipsis,
                )
                if (doubleColumnDisplay) {
                    IconButton(onClick = { actions.more(row.guid, row.profile) }, Modifier.remoteFocus().size(48.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_more_vert_24dp),
                            stringResource(R.string.acc_more),
                            Modifier.size(24.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                } else if (!compactActions) {
                    IconButton(onClick = { actions.share(row.guid, row.profile) }, Modifier.remoteFocus().size(48.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_share_24dp),
                            stringResource(R.string.title_configuration_share),
                            Modifier.size(24.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                    IconButton(onClick = { actions.edit(row.guid, row.profile) }, Modifier.remoteFocus().size(48.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_edit_24dp),
                            stringResource(R.string.acc_edit),
                            Modifier.size(24.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                    IconButton(onClick = { actions.remove(row.guid, row.remarks) }, Modifier.remoteFocus().size(48.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_delete_24dp),
                            stringResource(R.string.acc_delete),
                            Modifier.size(24.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                }
            }
            Spacer(modifier = Modifier.height(6.dp))
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                if (row.subscriptionBadge.isNotBlank()) {
                    val badgeSize = 24.dp * fontScale.coerceIn(1f, 1.5f)
                    Box(
                        Modifier
                            .sizeIn(minWidth = badgeSize, minHeight = badgeSize)
                            .padding(end = 6.dp)
                            .clip(CircleShape)
                            .background(MaterialTheme.colorScheme.primary.copy(alpha = 0.2f)),
                        Alignment.Center,
                    ) {
                        Text(
                            row.subscriptionBadge.uppercase(),
                            style = MaterialTheme.typography.labelSmall.copy(fontWeight = FontWeight.Bold),
                            color = MaterialTheme.colorScheme.primary,
                            modifier = Modifier.padding(horizontal = 4.dp),
                        )
                    }
                }
                Text(
                    row.statistics,
                    Modifier.weight(1f),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
            }
            if (row.subscriptionUsage.isNotBlank()) Text(row.subscriptionUsage,
                style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.primary)
            if (row.speedText.isNotBlank()) Text(row.speedText, style = MaterialTheme.typography.bodySmall,
                color = if (glass) colors.onSurfaceVariant else Color.Unspecified)
            Spacer(modifier = Modifier.height(6.dp))
            Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) {
                Text(
                    row.typeDescription,
                    modifier = Modifier.weight(1f, fill = false),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
                Spacer(modifier = Modifier.width(8.dp))
                Text(
                    testResult,
                    style = MaterialTheme.typography.bodySmall,
                    color = when {
                        glass && row.testDelayMillis < 0L -> MaterialTheme.colorScheme.error
                        glass -> MaterialTheme.colorScheme.tertiary
                        row.testDelayMillis < 0L -> colorPingRed
                        else -> colorPing
                    },
                    maxLines = 2,
                    overflow = TextOverflow.Ellipsis
                )
            }
            if (!doubleColumnDisplay && compactActions) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(top = 4.dp),
                    horizontalArrangement = Arrangement.End,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    IconButton(onClick = { actions.share(row.guid, row.profile) }, Modifier.remoteFocus().size(44.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_share_24dp),
                            stringResource(R.string.title_configuration_share),
                            Modifier.size(22.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                    IconButton(onClick = { actions.edit(row.guid, row.profile) }, Modifier.remoteFocus().size(44.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_edit_24dp),
                            stringResource(R.string.acc_edit),
                            Modifier.size(22.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                    IconButton(onClick = { actions.remove(row.guid, row.remarks) }, Modifier.remoteFocus().size(44.dp)) {
                        Icon(
                            painterResource(R.drawable.ic_delete_24dp),
                            stringResource(R.string.acc_delete),
                            Modifier.size(22.dp),
                            tint = if (glass) rowForeground else LocalContentColor.current,
                        )
                    }
                }
            }
        }
    }
}

internal fun shouldUseDoubleColumn(doubleColumnPref: Boolean, availableWidthDp: Float, fontScale: Float): Boolean =
    doubleColumnPref && availableWidthDp >= 420f && fontScale < 1.20f

internal fun shouldStackServerActions(availableWidthDp: Float, fontScale: Float): Boolean =
    availableWidthDp < 340f || fontScale >= 1.20f

internal suspend fun PagerState.navigateToPageOptimized(
    targetPage: Int,
    animateAdjacentPage: Boolean = true
) {
    if (pageCount <= 0) return
    val target = targetPage.coerceIn(0, pageCount - 1)
    val current = settledPage.coerceIn(0, pageCount - 1)
    if (target == current) return

    if (abs(target - current) == 1 && animateAdjacentPage) {
        animateScrollToPage(target)
    } else {
        scrollToPage(target)
    }
}


/** Follow the best rows only when the test began at the top; a user drag takes priority. */
@Composable
internal fun FollowPingListResults(active: Boolean, keys: List<String>, state: LazyListState) {
    var follow by remember(state, active) { mutableStateOf(active && state.firstVisibleItemIndex == 0 && state.firstVisibleItemScrollOffset == 0) }
    val dragged by state.interactionSource.collectIsDraggedAsState()
    LaunchedEffect(dragged) { if (dragged) follow = false }
    LaunchedEffect(keys, active, follow, dragged) {
        if (active && follow && !dragged && keys.isNotEmpty()) state.requestScrollToItem(0)
    }
}

@Composable
internal fun FollowPingGridResults(active: Boolean, keys: List<String>, state: LazyGridState) {
    var follow by remember(state, active) { mutableStateOf(active && state.firstVisibleItemIndex == 0 && state.firstVisibleItemScrollOffset == 0) }
    val dragged by state.interactionSource.collectIsDraggedAsState()
    LaunchedEffect(dragged) { if (dragged) follow = false }
    LaunchedEffect(keys, active, follow, dragged) {
        if (active && follow && !dragged && keys.isNotEmpty()) state.requestScrollToItem(0)
    }
}
