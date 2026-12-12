package com.v2ray.ang.ui.modules

import android.content.Intent
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Button
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.v2ray.ang.R
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.extension.toastSuccess
import com.v2ray.ang.handler.AndroidCoreStoreManager
import com.v2ray.ang.handler.CoreStoreItem
import com.v2ray.ang.handler.CoreStoreState
import com.v2ray.ang.ui.checkupdate.CheckUpdateActivity
import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.settings.OptionalAndroidCores
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun CoreUpdatesSection(autoCheckRemote: Boolean = false) {
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var items by remember { mutableStateOf<List<CoreStoreItem>>(emptyList()) }
    var checking by remember { mutableStateOf(false) }
    var busyItemId by remember { mutableStateOf<String?>(null) }
    var showSplitInstaller by remember { mutableStateOf(false) }

    fun refresh(checkRemote: Boolean) {
        if (checking) return
        checking = true
        scope.launch {
            try {
                items = AndroidCoreStoreManager.inspectCatalog(context, checkRemote = checkRemote)
            } finally {
                checking = false
            }
        }
    }

    LaunchedEffect(autoCheckRemote) {
        items = AndroidCoreStoreManager.inspectCatalog(context, checkRemote = false)
        if (autoCheckRemote) {
            refresh(checkRemote = true)
        }
    }

    fun updateGeoItem(target: CoreStoreItem) {
        if (busyItemId != null || checking) return
        busyItemId = target.id
        items = items.map {
            if (it.id == target.id) {
                it.copy(state = CoreStoreState.DOWNLOADING, progressFraction = 0f, detailText = null)
            } else {
                it
            }
        }
        scope.launch {
            try {
                val result = AndroidCoreStoreManager.installOrUpdateGeoRules(context, target) { fraction, verifying, detail ->
                    items = items.map {
                        if (it.id == target.id) {
                            it.copy(
                                state = if (verifying) CoreStoreState.VERIFYING else CoreStoreState.DOWNLOADING,
                                progressFraction = fraction,
                                detailText = detail,
                            )
                        } else {
                            it
                        }
                    }
                }
                result.onSuccess { tag ->
                    context.toastSuccess(context.getString(R.string.core_store_geo_updated_toast, tag))
                    items = AndroidCoreStoreManager.inspectCatalog(context, checkRemote = false)
                }.onFailure { err ->
                    context.toastError(R.string.core_store_geo_failed_toast)
                    items = items.map {
                        if (it.id == target.id) {
                            it.copy(
                                state = CoreStoreState.ERROR,
                                progressFraction = null,
                                detailText = err.message,
                            )
                        } else {
                            it
                        }
                    }
                }
            } catch (cancelled: CancellationException) {
                throw cancelled
            } finally {
                busyItemId = null
            }
        }
    }

    val glass = LocalGlassAppearance.current
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .then(if (glass) Modifier.glassPanel() else Modifier)
            .testTag("modules-core-store"),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(
                text = stringResource(R.string.core_store_title),
                style = MaterialTheme.typography.titleMedium,
                modifier = Modifier.semantics { heading() },
            )
            Text(
                text = stringResource(R.string.core_store_summary),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            FlowRow(
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                OutlinedButton(
                    onClick = { refresh(checkRemote = true) },
                    enabled = !checking && busyItemId == null,
                    modifier = Modifier.testTag("core-store-check"),
                ) {
                    Text(
                        stringResource(
                            if (checking) R.string.core_store_checking else R.string.core_store_check_button,
                        ),
                    )
                }
                val updatableGeo = items.firstOrNull {
                    it.canDownloadInApp &&
                        (it.state == CoreStoreState.UPDATE_AVAILABLE || it.state == CoreStoreState.NOT_INSTALLED)
                }
                Button(
                    onClick = {
                        when {
                            updatableGeo != null -> updateGeoItem(updatableGeo)
                            items.any { it.requiresSplitInstall } -> showSplitInstaller = true
                            items.any { it.state == CoreStoreState.UPDATE_AVAILABLE && it.requiresAppUpdate } ->
                                context.startActivity(Intent(context, CheckUpdateActivity::class.java))
                            else -> context.toastSuccess(R.string.core_store_all_up_to_date)
                        }
                    },
                    enabled = !checking && busyItemId == null && items.isNotEmpty(),
                    modifier = Modifier.testTag("core-store-update-all"),
                ) {
                    Text(stringResource(R.string.core_store_update_all))
                }
            }

            if (checking && items.isEmpty()) {
                AppLoadingPlaceholder(Modifier.fillMaxWidth().padding(vertical = 8.dp))
            }

            items.forEachIndexed { index, item ->
                if (index > 0) {
                    HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.45f))
                }
                CoreStoreItemRow(
                    item = item,
                    busy = busyItemId != null || checking,
                    onAction = {
                        when {
                            item.canDownloadInApp -> updateGeoItem(item)
                            item.requiresSplitInstall -> showSplitInstaller = !showSplitInstaller
                            item.requiresAppUpdate || item.state == CoreStoreState.REQUIRES_FULL_APK ->
                                context.startActivity(Intent(context, CheckUpdateActivity::class.java))
                        }
                    },
                )
            }

            if (showSplitInstaller) {
                HorizontalDivider(color = MaterialTheme.colorScheme.outlineVariant.copy(alpha = 0.45f))
                OptionalAndroidCores(showInstalledPackage = true)
            }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CoreStoreItemRow(
    item: CoreStoreItem,
    busy: Boolean,
    onAction: () -> Unit,
) {
    Column(
        modifier = Modifier
            .fillMaxWidth()
            .padding(vertical = 4.dp)
            .testTag("core-store-item-${item.id}"),
        verticalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        Row(
            modifier = Modifier.fillMaxWidth(),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                Text(
                    text = stringResource(item.titleRes),
                    style = MaterialTheme.typography.titleSmall,
                )
                Text(
                    text = stringResource(item.subtitleRes),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            CoreStoreActionButton(item = item, busy = busy, onClick = onAction)
        }

        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            CoreStoreStatusBadge(state = item.state)
            val installedLabel = item.installedVersion?.let {
                stringResource(R.string.core_store_version_badge, it)
            } ?: stringResource(R.string.core_store_not_installed_version)
            CoreStoreMetaChip(text = installedLabel)

            val latest = item.latestVersion
            if (!latest.isNullOrBlank() && latest != item.installedVersion) {
                CoreStoreMetaChip(text = stringResource(R.string.core_store_latest_badge, latest))
            }
        }

        if (item.state == CoreStoreState.DOWNLOADING || item.state == CoreStoreState.VERIFYING) {
            val fraction = item.progressFraction
            if (fraction == null) {
                AppLoadingPlaceholder(Modifier.fillMaxWidth().padding(top = 2.dp))
            } else {
                LinearProgressIndicator(
                    progress = { fraction.coerceIn(0f, 1f) },
                    modifier = Modifier.fillMaxWidth(),
                )
            }
            item.detailText?.takeIf { it.isNotBlank() }?.let { detail ->
                Text(
                    text = detail,
                    style = MaterialTheme.typography.labelSmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        } else if (item.state == CoreStoreState.ERROR && !item.detailText.isNullOrBlank()) {
            Text(
                text = item.detailText,
                style = MaterialTheme.typography.labelSmall,
                color = MaterialTheme.colorScheme.error,
            )
        }
    }
}

@Composable
private fun CoreStoreActionButton(
    item: CoreStoreItem,
    busy: Boolean,
    onClick: () -> Unit,
) {
    val labelRes = when {
        item.canDownloadInApp && item.state == CoreStoreState.NOT_INSTALLED -> R.string.core_store_action_install
        item.canDownloadInApp -> R.string.core_store_action_update
        item.requiresSplitInstall -> R.string.core_store_action_split_install
        item.requiresAppUpdate || item.state == CoreStoreState.REQUIRES_FULL_APK -> R.string.core_store_action_app_update
        else -> null
    }
    if (labelRes != null) {
        val enabled = !busy &&
            item.state != CoreStoreState.DOWNLOADING &&
            item.state != CoreStoreState.VERIFYING &&
            item.state != CoreStoreState.CHECKING
        FilledTonalButton(
            onClick = onClick,
            enabled = enabled,
            modifier = Modifier.testTag("core-store-action-${item.id}"),
        ) {
            Text(stringResource(labelRes), maxLines = 1)
        }
    }
}

@Composable
private fun CoreStoreStatusBadge(state: CoreStoreState) {
    val (labelRes, bg, fg) = when (state) {
        CoreStoreState.UP_TO_DATE -> Triple(
            R.string.core_store_status_up_to_date,
            MaterialTheme.colorScheme.secondaryContainer,
            MaterialTheme.colorScheme.onSecondaryContainer,
        )
        CoreStoreState.BUNDLED_READY -> Triple(
            R.string.core_store_status_bundled,
            MaterialTheme.colorScheme.secondaryContainer,
            MaterialTheme.colorScheme.onSecondaryContainer,
        )
        CoreStoreState.UPDATE_AVAILABLE -> Triple(
            R.string.core_store_status_update_available,
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
        )
        CoreStoreState.SPLIT_AVAILABLE -> Triple(
            R.string.core_store_status_split_available,
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
        )
        CoreStoreState.NOT_INSTALLED -> Triple(
            R.string.core_store_status_not_installed,
            MaterialTheme.colorScheme.tertiaryContainer,
            MaterialTheme.colorScheme.onTertiaryContainer,
        )
        CoreStoreState.REQUIRES_FULL_APK -> Triple(
            R.string.core_store_status_full_apk,
            MaterialTheme.colorScheme.surfaceVariant,
            MaterialTheme.colorScheme.onSurfaceVariant,
        )
        CoreStoreState.CHECKING -> Triple(
            R.string.core_store_checking,
            MaterialTheme.colorScheme.surfaceVariant,
            MaterialTheme.colorScheme.onSurfaceVariant,
        )
        CoreStoreState.DOWNLOADING -> Triple(
            R.string.core_store_status_downloading,
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
        )
        CoreStoreState.VERIFYING -> Triple(
            R.string.core_store_status_verifying,
            MaterialTheme.colorScheme.primaryContainer,
            MaterialTheme.colorScheme.onPrimaryContainer,
        )
        CoreStoreState.ERROR -> Triple(
            R.string.core_store_status_error,
            MaterialTheme.colorScheme.errorContainer,
            MaterialTheme.colorScheme.onErrorContainer,
        )
    }
    Surface(
        shape = MaterialTheme.shapes.small,
        color = bg,
        contentColor = fg,
    ) {
        Text(
            text = stringResource(labelRes),
            style = MaterialTheme.typography.labelSmall,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
        )
    }
}

@Composable
private fun CoreStoreMetaChip(text: String) {
    Surface(
        shape = MaterialTheme.shapes.small,
        color = MaterialTheme.colorScheme.surfaceContainerHighest,
        contentColor = MaterialTheme.colorScheme.onSurfaceVariant,
    ) {
        Text(
            text = text,
            style = MaterialTheme.typography.labelSmall,
            modifier = Modifier.padding(horizontal = 8.dp, vertical = 3.dp),
        )
    }
}
