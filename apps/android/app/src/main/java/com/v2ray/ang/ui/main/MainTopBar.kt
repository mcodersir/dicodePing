package com.v2ray.ang.ui.main

import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.wrapContentSize
import androidx.compose.foundation.rememberScrollState
import com.v2ray.ang.ui.compose.GlassDropdownMenu
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.runtime.LaunchedEffect
import android.app.UiModeManager
import android.content.Context
import android.content.res.Configuration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalInputModeManager
import androidx.compose.ui.input.InputMode
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.verticalScrollbar

@Composable
fun MainTopBar(
    isLoading: Boolean,
    showSearch: Boolean,
    searchQuery: String,
    onSearchQueryChange: (String) -> Unit,
    onSearchClose: () -> Unit,
    onSearchToggle: (Boolean) -> Unit,
    onMenuClick: () -> Unit,
    isAutoConnecting: Boolean,
    onSmartConnect: (Boolean) -> Unit,
    onAction: (MainAction) -> Unit,
    onMoreMenuAction: (MainMoreMenuAction) -> Unit,
    onNativeMethods: () -> Unit = {},
    onFox: () -> Unit = {}
) {
    val initialFocus = remember { FocusRequester() }
    val context = LocalContext.current
    val inputModeManager = LocalInputModeManager.current
    LaunchedEffect(Unit) {
        val television = (context.getSystemService(Context.UI_MODE_SERVICE) as? UiModeManager)?.currentModeType == Configuration.UI_MODE_TYPE_TELEVISION
        if (television && !showSearch && !com.v2ray.ang.BuildConfig.TV_BUILD) {
            // Compose clickable controls reject focus in touch mode. TV starts with remote input.
            inputModeManager.requestInputMode(InputMode.Keyboard)
            initialFocus.requestFocus()
        }
    }
    var showConnectMenu by remember { mutableStateOf(false) }
    var showImportMenu by remember { mutableStateOf(false) }
    var showMenu by remember { mutableStateOf(false) }
    val importMenuScrollState = rememberScrollState()
    val moreMenuScrollState = rememberScrollState()
    // Window bounds respond to split screen and resizing. Inset types can overlap, so subtract
    // their union once. The keyboard does not change this cap; the popup measures its own space.
    val windowDpWidth = LocalWindowInfo.current.containerDpSize.width
    val compactActions = windowDpWidth < 380.dp || LocalDensity.current.fontScale >= 1.25f
    val actionButtonModifier = if (compactActions) {
        Modifier.remoteFocus().size(width = 38.dp, height = 48.dp)
    } else {
        Modifier.remoteFocus()
    }
    val chrome = WindowInsets.systemBars.union(WindowInsets.displayCutout).asPaddingValues()
    val maxMenuHeight = (
        LocalWindowInfo.current.containerDpSize.height -
            chrome.calculateTopPadding() - chrome.calculateBottomPadding() - 20.dp
        ).coerceAtLeast(72.dp)

    AppTopBar(
        title = stringResource(R.string.title_server),
        onBackClick = {},
        isLoading = isLoading,
        isSearchActive = showSearch,
        searchQuery = searchQuery,
        onSearchQueryChange = onSearchQueryChange,
        onSearchClose = onSearchClose,
        searchPlaceholder = stringResource(R.string.menu_item_search),
        navigationIcon = {
            if (showSearch) {
                IconButton(onClick = onSearchClose, modifier = Modifier.remoteFocus()) {
                    Icon(painterResource(R.drawable.ic_arrow_back_24dp), contentDescription = stringResource(R.string.acc_back))
                }
            } else {
                IconButton(onClick = onMenuClick, modifier = Modifier.remoteFocus().focusRequester(initialFocus)) {
                    Icon(painterResource(R.drawable.ic_menu_24dp), contentDescription = stringResource(R.string.acc_open_menu))
                }
            }
        },
        actions = {
            if (!showSearch) {
                IconButton(onClick = onFox, modifier = actionButtonModifier) {
                    Icon(painterResource(R.drawable.ic_fox_24dp), contentDescription = stringResource(R.string.fox_title))
                }
                Box {
                    IconButton(onClick = { if (isAutoConnecting) onSmartConnect(true) else showConnectMenu = true }, modifier = actionButtonModifier) {
                        if (isAutoConnecting) AppLoadingPlaceholder(Modifier.size(20.dp, 6.dp), compact = true)
                        else Icon(painterResource(R.drawable.ic_flash_on_24dp), contentDescription = stringResource(R.string.connect_menu))
                    }
                    GlassDropdownMenu(expanded = showConnectMenu, onDismissRequest = { showConnectMenu = false }) {
                        androidx.compose.material3.DropdownMenuItem(
                            text = { androidx.compose.material3.Text(stringResource(R.string.connect_quick)) },
                            onClick = { showConnectMenu = false; onSmartConnect(true) })
                        androidx.compose.material3.DropdownMenuItem(
                            text = { androidx.compose.material3.Text(stringResource(R.string.fab_auto_connect_best)) },
                            onClick = { showConnectMenu = false; onSmartConnect(false) })
                    }
                }
            }
            if (!showSearch) Box(modifier = Modifier.wrapContentSize(Alignment.TopEnd)) {
                IconButton(onClick = { showImportMenu = true }, modifier = actionButtonModifier) {
                    Icon(painterResource(R.drawable.ic_add_24dp), contentDescription = stringResource(R.string.acc_add))
                }
                GlassDropdownMenu(
                    expanded = showImportMenu,
                    onDismissRequest = { showImportMenu = false },
                    scrollState = importMenuScrollState,
                    modifier = Modifier
                        .heightIn(max = maxMenuHeight)
                        .verticalScrollbar(importMenuScrollState)
                ) {
                    androidx.compose.material3.DropdownMenuItem(
                        text = { androidx.compose.material3.Text(stringResource(R.string.native_methods_title)) },
                        onClick = { showImportMenu = false; onNativeMethods() },
                    )
                    androidx.compose.material3.DropdownMenuItem(
                        text = { androidx.compose.material3.Text(stringResource(R.string.menu_item_import_config_proxy_chain)) },
                        onClick = { showImportMenu = false; onAction(MainAction.ImportManually(com.v2ray.ang.enums.EConfigType.PROXYCHAIN.value)) })
                    ImportMenuContent(
                        onAction = { action ->
                            showImportMenu = false
                            onAction(action)
                        }
                    )
                }
            }
            if (!showSearch) Box(modifier = Modifier.wrapContentSize(Alignment.TopEnd)) {
                IconButton(onClick = { showMenu = true }, modifier = actionButtonModifier) {
                    Icon(painterResource(R.drawable.ic_more_vert_24dp), contentDescription = stringResource(R.string.acc_more))
                }
                GlassDropdownMenu(
                    expanded = showMenu,
                    onDismissRequest = { showMenu = false },
                    scrollState = moreMenuScrollState,
                    modifier = Modifier
                        .heightIn(max = maxMenuHeight)
                        .verticalScrollbar(moreMenuScrollState)
                ) {
                    androidx.compose.material3.DropdownMenuItem(
                        text = { androidx.compose.material3.Text(stringResource(R.string.menu_item_search)) },
                        leadingIcon = { Icon(painterResource(R.drawable.ic_search_24dp), contentDescription = null) },
                        onClick = {
                            showMenu = false
                            onSearchToggle(true)
                        },
                    )
                    MoreMenuContent { action ->
                        showMenu = false
                        onMoreMenuAction(action)
                    }
                }
            }
        }
    )
}
