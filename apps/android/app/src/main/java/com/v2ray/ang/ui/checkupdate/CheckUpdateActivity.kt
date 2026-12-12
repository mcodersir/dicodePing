package com.v2ray.ang.ui.checkupdate

import android.content.Intent
import android.os.Bundle
import androidx.activity.viewModels
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.ToastType
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import com.v2ray.ang.ui.compose.AppScaffold as Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.v2ray.ang.BuildConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.CoreNativeManager
import com.v2ray.ang.ui.base.BaseComponentActivity
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.NavigationBarsSpacer
import com.v2ray.ang.ui.compose.SettingsMenuItem
import com.v2ray.ang.ui.compose.SettingsSwitchItem
import com.v2ray.ang.ui.compose.VersionInfoBlock
import com.v2ray.ang.ui.compose.glassPanel
import com.v2ray.ang.ui.compose.verticalScrollbar
import com.v2ray.ang.ui.modules.ModulesActivity
import com.v2ray.ang.ui.settings.OptionalAndroidCores
import com.v2ray.ang.util.Utils

class CheckUpdateActivity : BaseComponentActivity() {

    private val viewModel: CheckUpdateViewModel by viewModels()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) {
            viewModel.checkForUpdates()
        }
    }

    @Composable
    override fun ScreenContent() {
        CheckUpdateScreen(viewModel = viewModel, onBackClick = { finish() })
    }
}

@Composable
private fun GuidedUpdateStepsStrip(activeStep: Int) {
    val glass = LocalGlassAppearance.current
    val steps = listOf(
        1 to R.string.dicode_update_step_1,
        2 to R.string.dicode_update_step_2,
        3 to R.string.dicode_update_step_3,
        4 to R.string.dicode_update_step_4,
    )
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 6.dp)
            .then(if (glass) Modifier.glassPanel() else Modifier)
            .testTag("check-update-steps-strip"),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = stringResource(R.string.dicode_update_steps_title),
                style = MaterialTheme.typography.titleSmall,
                modifier = Modifier.semantics { heading() },
            )
            LinearProgressIndicator(
                progress = { (activeStep.coerceIn(1, 4)) / 4f },
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                steps.forEach { (stepNumber, labelRes) ->
                    val current = stepNumber == activeStep
                    val completed = stepNumber < activeStep
                    val bg = when {
                        current -> MaterialTheme.colorScheme.primaryContainer
                        completed -> MaterialTheme.colorScheme.secondaryContainer
                        else -> MaterialTheme.colorScheme.surfaceContainerHighest
                    }
                    val fg = when {
                        current -> MaterialTheme.colorScheme.onPrimaryContainer
                        completed -> MaterialTheme.colorScheme.onSecondaryContainer
                        else -> MaterialTheme.colorScheme.onSurfaceVariant
                    }
                    Surface(
                        shape = MaterialTheme.shapes.small,
                        color = bg,
                        contentColor = fg,
                        modifier = Modifier.testTag("check-update-step-$stepNumber"),
                    ) {
                        Text(
                            text = stringResource(labelRes),
                            style = MaterialTheme.typography.labelSmall,
                            maxLines = 1,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                        )
                    }
                }
            }
        }
    }
}

@Composable
fun CheckUpdateScreen(
    viewModel: CheckUpdateViewModel,
    onBackClick: () -> Unit
) {
    val context = LocalContext.current
    val directUpgrade = supportsDirectUpgrade(context.packageName)
    var upgradeRequest by remember { mutableStateOf<AndroidUpgradeRequest?>(null) }
    var upgradeStep by remember { mutableStateOf(AndroidUpgradeStep.IDLE) }

    val isLoading by viewModel.isLoading.collectAsStateWithLifecycle()
    val checkPreRelease by viewModel.checkPreRelease.collectAsStateWithLifecycle()
    val showUpdateDialog by viewModel.showUpdateDialog.collectAsStateWithLifecycle()
    val updateResult by viewModel.updateResult.collectAsStateWithLifecycle()

    val activeStep = when {
        upgradeStep == AndroidUpgradeStep.PERMISSION_REQUIRED ||
            upgradeStep == AndroidUpgradeStep.READY_TO_INSTALL ||
            upgradeStep == AndroidUpgradeStep.INSTALLER_OPENED -> 4
        upgradeRequest != null ||
            upgradeStep == AndroidUpgradeStep.DOWNLOADING ||
            upgradeStep == AndroidUpgradeStep.VERIFYING -> 3
        updateResult?.hasUpdate == true -> 2
        else -> 1
    }

    val libVersion = CoreNativeManager.getLibVersion()
    val versionText = "v${BuildConfig.VERSION_NAME} ($libVersion)"

    Scaffold(
        contentWindowInsets = WindowInsets(0),
        topBar = {
            AppTopBar(
                title = stringResource(R.string.update_check_for_update),
                onBackClick = onBackClick,
                isLoading = isLoading
            )
        }
    ) { innerPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
                .verticalScroll(rememberScrollState())
        ) {
            VersionInfoBlock(versionText = versionText)
            Column(Modifier.fillMaxWidth().padding(start = 16.dp, top = 14.dp, end = 16.dp)) {
                Text(
                    text = stringResource(R.string.dicode_app_release_updates),
                    style = MaterialTheme.typography.titleMedium,
                    modifier = Modifier.semantics { heading() },
                )
                Text(
                    text = stringResource(R.string.dicode_app_release_updates_summary),
                    modifier = Modifier.padding(top = 4.dp),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            SettingsSwitchItem(
                icon = painterResource(R.drawable.ic_source_code_24dp),
                title = stringResource(R.string.update_check_pre_release),
                summary = stringResource(R.string.dicode_preview_updates_summary),
                checked = checkPreRelease,
                onCheckedChange = { viewModel.toggleCheckPreRelease(it) }
            )
            SettingsMenuItem(
                icon = painterResource(R.drawable.ic_check_update_24dp),
                title = stringResource(if (isLoading) R.string.dicode_update_in_progress else R.string.update_check_for_update),
                enabled = !isLoading,
                onClick = { viewModel.checkForUpdates() }
            )
            GuidedUpdateStepsStrip(activeStep = activeStep)
            Spacer(Modifier.height(8.dp))
            AndroidUpgradePanel(
                request = upgradeRequest,
                onStepChanged = { upgradeStep = it },
            )
            SettingsMenuItem(
                icon = painterResource(R.drawable.ic_routing_24dp),
                title = stringResource(R.string.core_store_open_in_modules),
                subtitle = stringResource(R.string.core_store_open_in_modules_summary),
                onClick = {
                    context.startActivity(
                        Intent(context, ModulesActivity::class.java)
                            .putExtra(ModulesActivity.EXTRA_OPEN_CORE_UPDATES, true)
                    )
                },
            )
            OptionalAndroidCores(showInstalledPackage = true)
            NavigationBarsSpacer()
        }
    }

    if (showUpdateDialog && updateResult != null) {
        val result = updateResult!!
        GlassAlertDialog(
            onDismissRequest = { viewModel.dismissUpdateDialog() },
            kind = ToastType.INFO,
            title = { Text(stringResource(R.string.update_new_version_found, result.latestVersion ?: "")) },
            text = {
                val scrollState = rememberScrollState()
                Text(
                    text = result.releaseNotes.orEmpty(),
                    modifier = Modifier
                        .fillMaxWidth()
                        .verticalScrollbar(scrollState)
                        .verticalScroll(scrollState)
                )
            },
            confirmButton = {
                TextButton(
                    enabled = result.downloadUrl != null && (!directUpgrade || result.latestVersion != null),
                    onClick = {
                        viewModel.dismissUpdateDialog()
                        val url = result.downloadUrl ?: return@TextButton
                        if (directUpgrade) {
                            val version = result.latestVersion ?: return@TextButton
                            upgradeRequest = AndroidUpgradeRequest(url, version)
                        } else {
                            Utils.openUri(context, url)
                        }
                    },
                ) {
                    Text(stringResource(if (directUpgrade) R.string.dicode_upgrade_download_action else R.string.update_now))
                }
            },
            dismissButton = {
                TextButton(onClick = { viewModel.dismissUpdateDialog() }) {
                    Text(stringResource(R.string.action_cancel))
                }
            },
            containerColor = MaterialTheme.colorScheme.surface
        )
    }
}

@Composable
private fun GuidedUpdateStepsStrip(activeStep: Int) {
    val glass = LocalGlassAppearance.current
    val steps = listOf(
        1 to R.string.dicode_update_step_1,
        2 to R.string.dicode_update_step_2,
        3 to R.string.dicode_update_step_3,
        4 to R.string.dicode_update_step_4,
    )
    Surface(
        modifier = Modifier
            .fillMaxWidth()
            .padding(horizontal = 16.dp, vertical = 6.dp)
            .then(if (glass) Modifier.glassPanel() else Modifier)
            .testTag("check-update-steps-strip"),
        color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainerLow,
        contentColor = MaterialTheme.colorScheme.onSurface,
        shape = MaterialTheme.shapes.large,
    ) {
        Column(
            modifier = Modifier
                .fillMaxWidth()
                .padding(12.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Text(
                text = stringResource(R.string.dicode_update_steps_title),
                style = MaterialTheme.typography.titleSmall,
                modifier = Modifier.semantics { heading() },
            )
            LinearProgressIndicator(
                progress = { (activeStep.coerceIn(1, 4)) / 4f },
                modifier = Modifier.fillMaxWidth(),
            )
            Row(
                modifier = Modifier
                    .fillMaxWidth()
                    .horizontalScroll(rememberScrollState()),
                horizontalArrangement = Arrangement.spacedBy(6.dp),
            ) {
                steps.forEach { (stepNumber, labelRes) ->
                    val current = stepNumber == activeStep
                    val completed = stepNumber < activeStep
                    val bg = when {
                        current -> MaterialTheme.colorScheme.primaryContainer
                        completed -> MaterialTheme.colorScheme.secondaryContainer
                        else -> MaterialTheme.colorScheme.surfaceContainerHighest
                    }
                    val fg = when {
                        current -> MaterialTheme.colorScheme.onPrimaryContainer
                        completed -> MaterialTheme.colorScheme.onSecondaryContainer
                        else -> MaterialTheme.colorScheme.onSurfaceVariant
                    }
                    Surface(
                        shape = MaterialTheme.shapes.small,
                        color = bg,
                        contentColor = fg,
                        modifier = Modifier.testTag("check-update-step-$stepNumber"),
                    ) {
                        Text(
                            text = stringResource(labelRes),
                            style = MaterialTheme.typography.labelSmall,
                            maxLines = 1,
                            modifier = Modifier.padding(horizontal = 10.dp, vertical = 5.dp),
                        )
                    }
                }
            }
        }
    }
}
