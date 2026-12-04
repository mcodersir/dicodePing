package com.v2ray.ang.ui.base

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import com.v2ray.ang.ui.compose.AppScaffold as Scaffold
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.compose.AppTopBar

/**
 * PattNG: an editor screen while what it opens on is read off the main thread, see [EditorViewModel.openedWith]: its top
 * bar, titled [title], with Back, which [onBackClick] takes, and a static form placeholder.
 */
@Composable
fun EditorLoading(title: String, onBackClick: () -> Unit) {
    Scaffold(
        contentWindowInsets = WindowInsets(0),
        topBar = { AppTopBar(title = title, onBackClick = onBackClick, isLoading = true) }
    ) { innerPadding ->
        if (LocalGlassAppearance.current) {
            Column(
                Modifier.fillMaxSize().padding(innerPadding).padding(12.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Column(Modifier.fillMaxWidth().glassPanel().padding(16.dp)) {
                    AppLoadingPlaceholder(Modifier.fillMaxWidth())
                }
            }
        }
    }
}
