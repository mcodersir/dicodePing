package com.v2ray.ang.ui.main

import androidx.compose.ui.res.stringResource

import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.view.KeyEvent
import androidx.activity.compose.BackHandler
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import com.v2ray.ang.ui.compose.GlassAlertDialog
import com.v2ray.ang.ui.compose.ToastType
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Composable
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.lifecycle.lifecycleScope
import com.v2ray.ang.AngApplication
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.dto.entities.ProfileItem
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.enums.PermissionType
import com.v2ray.ang.extension.toast
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.extension.toastSuccess
import com.v2ray.ang.dto.CheckUpdateResult
import com.v2ray.ang.handler.AndroidCoreStoreManager
import com.v2ray.ang.handler.CoreUpdateSummary
import com.v2ray.ang.handler.UpdateCheckerManager
import com.v2ray.ang.handler.AngConfigManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsChangeManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.ui.AboutActivity
import com.v2ray.ang.ui.backup.BackupActivity
import com.v2ray.ang.ui.base.HelperBaseComponentActivity
import com.v2ray.ang.ui.checkupdate.CheckUpdateActivity
import com.v2ray.ang.ui.domainfilter.DomainFilterActivity
import com.v2ray.ang.ui.logcat.LogcatActivity
import com.v2ray.ang.ui.modules.ModulesActivity
import com.v2ray.ang.ui.perappproxy.PerAppProxyActivity
import com.v2ray.ang.ui.routing.RoutingSettingActivity
import com.v2ray.ang.ui.server.ProfileEditorResult
import com.v2ray.ang.ui.server.ServerAetherActivity
import com.v2ray.ang.ui.server.ServerCustomConfigActivity
import com.v2ray.ang.ui.server.ServerGroupActivity
import com.v2ray.ang.ui.server.ServerHttpActivity
import com.v2ray.ang.ui.server.ServerHysteria2Activity
import com.v2ray.ang.ui.server.ServerProxyChainActivity
import com.v2ray.ang.ui.server.ServerShadowsocksActivity
import com.v2ray.ang.ui.server.ServerSocksActivity
import com.v2ray.ang.ui.server.ServerTrojanActivity
import com.v2ray.ang.ui.server.ServerVlessActivity
import com.v2ray.ang.ui.server.ServerVmessActivity
import com.v2ray.ang.ui.server.ServerWireguardActivity
import com.v2ray.ang.ui.settings.SettingsActivity
import com.v2ray.ang.ui.shortcuts.ShortcutVpnConsent
import com.v2ray.ang.ui.subscription.SubSettingActivity
import com.v2ray.ang.ui.userasset.UserAssetActivity
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull

private val coreUpdateCheckedThisSession = java.util.concurrent.atomic.AtomicBoolean(false)

class MainActivity : HelperBaseComponentActivity() {

    private val mainViewModel: MainViewModel by viewModels {
        MainViewModel.Factory(application, MainRepository(application as AngApplication))
    }

    private val requestStartupNotifications =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) {
            // Denying notifications must not disable the VPN. Wait for the
            // permission dialog to finish before startup can ask for VPN consent.
            mainViewModel.onAction(MainAction.Initialize)
        }

    private var vpnPermissionRequestVersion: String? = null
    private val requestVpnPermission =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
            val version = vpnPermissionRequestVersion
            vpnPermissionRequestVersion = null
            if (it.resultCode == RESULT_OK && version != null && LauncherManager.isConnectionRequestCurrent(version)) startV2Ray()
        }

    private val profileEditorLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            if (result.resultCode != RESULT_OK) return@registerForActivityResult
            val data = result.data ?: return@registerForActivityResult
            val action = data.getStringExtra(ProfileEditorResult.EXTRA_ACTION)
                ?: return@registerForActivityResult
            if (action != ProfileEditorResult.ACTION_SAVED &&
                action != ProfileEditorResult.ACTION_DELETED
            ) return@registerForActivityResult
            val restartService = data.getBooleanExtra(
                ProfileEditorResult.EXTRA_RESTART_SERVICE, false
            )
            val selectedProfileSaved = action == ProfileEditorResult.ACTION_SAVED &&
                data.getStringExtra(ProfileEditorResult.EXTRA_GUID) == mainViewModel.uiState.value.selectedGuid
            mainViewModel.onAction(MainAction.RefreshGroups)
            if (restartService || selectedProfileSaved) LauncherManager.restartService(this)
        }

    private val settingsActivityLauncher =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
            val restartService = SettingsChangeManager.consumeRestartService()
            val refreshGroups = SettingsChangeManager.consumeSetupGroupTab()
            mainViewModel.refreshUiSettings()
            if (refreshGroups) mainViewModel.onAction(MainAction.RefreshGroups)
            if (restartService) LauncherManager.restartService(this)
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (MmkvManager.decodeSettingsBool(ONBOARDING_514, false)) startAfterAppearanceSetup()
    }

    private fun startAfterAppearanceSetup() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            androidx.core.content.ContextCompat.checkSelfPermission(this, android.Manifest.permission.POST_NOTIFICATIONS) != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            requestStartupNotifications.launch(android.Manifest.permission.POST_NOTIFICATIONS)
        } else {
            mainViewModel.onAction(MainAction.Initialize)
        }
    }

    override fun onStart() {
        super.onStart()
        // The service can have gone away while the screen was not shown, without a word if its process died.
        mainViewModel.onAction(MainAction.RefreshServiceState)
    }

    @Composable
    override fun ScreenContent() {
        val setupComplete = remember { mutableStateOf(MmkvManager.decodeSettingsBool(ONBOARDING_514, false)) }
        if (!setupComplete.value) {
            val moduleSnapshot = remember { mutableStateOf<ModulePreferenceRecord?>(null) }
            val setupSaving = remember { mutableStateOf(false) }
            LaunchedEffect(Unit) {
                moduleSnapshot.value = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
            }
            AppearanceSetup(moduleSnapshot.value, setupSaving.value) { choices ->
                if (!setupSaving.value) {
                    setupSaving.value = true
                    lifecycleScope.launch {
                        try {
                            if (choices != null && !withContext(Dispatchers.IO) {
                                    MmkvManager.saveOnboardingModules(choices.modules, choices.moduleBaseline)
                                }) {
                                moduleSnapshot.value = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                                toastError(R.string.connection_modules_save_failed)
                                return@launch
                            }
                            choices?.theme?.let(com.v2ray.ang.ui.compose.ThemeManager::setThemeMode)
                            choices?.scene?.let(com.v2ray.ang.ui.compose.ThemeManager::setGlassScene)
                            MmkvManager.encodeSettings(APPEARANCE_SETUP_503, true)
                            MmkvManager.encodeSettings(ONBOARDING_514, true)
                            setupComplete.value = true
                            choices?.language?.let(com.v2ray.ang.handler.AppLocaleManager::setApplicationLanguage)
                            startAfterAppearanceSetup()
                        } finally {
                            setupSaving.value = false
                        }
                    }
                }
            }
            return
        }
        val update = remember { mutableStateOf<CheckUpdateResult?>(null) }
        val coreUpdateNotice = remember { mutableStateOf<CoreUpdateSummary?>(null) }
        LaunchedEffect(Unit) {
            try {
                update.value = UpdateCheckerManager.checkForUpdate().takeIf { it.hasUpdate }
            } catch (cancelled: kotlinx.coroutines.CancellationException) {
                throw cancelled
            } catch (failure: Exception) {
                LogUtil.i(AppConfig.TAG, "Startup update check failed: ${failure.javaClass.simpleName}")
            }
        }
        LaunchedEffect(Unit) {
            if (coreUpdateCheckedThisSession.compareAndSet(false, true)) {
                try {
                    withContext(Dispatchers.IO) {
                        runCatching { AndroidCoreStoreManager.autoUpdateGeoRulesIfNeeded(this@MainActivity) }
                        coreUpdateNotice.value = AndroidCoreStoreManager.checkAvailableUpdates(this@MainActivity)
                    }
                } catch (cancelled: kotlinx.coroutines.CancellationException) {
                    throw cancelled
                } catch (failure: Exception) {
                    LogUtil.i(AppConfig.TAG, "Startup core store check failed: ${failure.javaClass.simpleName}")
                }
            }
        }
        val showWhatsNew = remember { mutableStateOf(shouldShowWhatsNew()) }
        fun dismissWhatsNew() {
            markWhatsNewSeen()
            showWhatsNew.value = false
        }
        val promptCount = remember {
            MmkvManager.decodeSettingsInt(AppConfig.PREF_TELEGRAM_PROMPT_COUNT, 0)
        }
        val showTelegramPrompt = remember { mutableStateOf(promptCount < 3) }
        fun dismissTelegramPrompt() {
            MmkvManager.encodeSettings(AppConfig.PREF_TELEGRAM_PROMPT_COUNT, promptCount + 1)
            showTelegramPrompt.value = false
        }
        BackHandler { moveTaskToBack(false) }
        MainScreen(
            mainViewModel = mainViewModel,
            onAction = { action ->
                when (action) {
                    MainAction.ToggleService -> handleFabAction()
                    is MainAction.ConnectServer -> {
                        mainViewModel.cancelAllPing()
                        mainViewModel.selectForConnection(action.guid)
                        // An explicit connect must not toggle off a session that finished starting after the tap.
                        LauncherManager.restartServiceOrStart(this, ::requestServiceStart)
                    }
                    MainAction.TestCurrentServer -> handleLayoutTestClick()
                    MainAction.ImportQRcode -> importQRcode()
                    MainAction.ImportClipboard -> importClipboard()
                    MainAction.ImportConfigLocal -> importConfigLocal()
                    is MainAction.ImportManually -> importManually(action.type)
                    MainAction.RestartService -> LauncherManager.restartServiceOrStart(this, ::requestServiceStart)
                    MainAction.LocateSelectedServer -> mainViewModel.triggerLocateSelectedServer()
                    is MainAction.SelectServer -> setSelectServer(action.guid)
                    is MainAction.EditServer -> editServer(action.guid, action.profile)
                    is MainAction.ShareClipboard -> shareToClipboard(action.guid)
                    is MainAction.ShareFullContent -> shareFullContentAsync(action.guid)
                    else -> mainViewModel.onAction(action)
                }
            },
            onNavigate = { route -> navigateTo(route) },
        )
        if (showWhatsNew.value) {
            WhatsNewDialog(onDismiss = ::dismissWhatsNew)
        } else if (update.value != null) {
            val version = update.value?.latestVersion.orEmpty()
            GlassAlertDialog(
                onDismissRequest = { update.value = null },
                kind = ToastType.INFO,
                title = { Text(stringResource(R.string.dicode_update_available)) },
                text = { Text(stringResource(R.string.dicode_update_version, version)) },
                confirmButton = {
                    TextButton(onClick = {
                        update.value = null
                        startActivity(Intent(this, CheckUpdateActivity::class.java))
                    }) { Text(stringResource(R.string.dicode_update_open)) }
                },
                dismissButton = {
                    TextButton(onClick = { update.value = null }) {
                        Text(stringResource(R.string.dicode_channel_later))
                    }
                }
            )
        } else if (coreUpdateNotice.value != null) {
            val summary = coreUpdateNotice.value!!
            val isSplit = summary.splitAvailable
            val titleText = if (isSplit) {
                stringResource(R.string.core_store_modal_title)
            } else {
                stringResource(R.string.dicode_update_available)
            }
            val bodyText = if (isSplit) {
                stringResource(R.string.core_store_modal_body_split)
            } else {
                stringResource(R.string.dicode_update_version, summary.appUpdateVersion.orEmpty())
            }
            GlassAlertDialog(
                onDismissRequest = { coreUpdateNotice.value = null },
                kind = ToastType.INFO,
                title = { Text(titleText) },
                text = { Text(bodyText) },
                confirmButton = {
                    TextButton(onClick = {
                        coreUpdateNotice.value = null
                        if (isSplit) {
                            settingsActivityLauncher.launch(
                                Intent(this, ModulesActivity::class.java)
                                    .putExtra(ModulesActivity.EXTRA_OPEN_CORE_UPDATES, true)
                            )
                        } else {
                            startActivity(Intent(this, CheckUpdateActivity::class.java))
                        }
                    }) {
                        Text(
                            stringResource(
                                if (isSplit) R.string.core_store_modal_open else R.string.dicode_update_open
                            )
                        )
                    }
                },
                dismissButton = {
                    TextButton(onClick = { coreUpdateNotice.value = null }) {
                        Text(stringResource(R.string.dicode_channel_later))
                    }
                }
            )
        } else if (showTelegramPrompt.value) {
            GlassAlertDialog(
                onDismissRequest = ::dismissTelegramPrompt,
                title = { Text(stringResource(R.string.dicode_channel_title)) },
                text = { Text(stringResource(R.string.dicode_channel_hint)) },
                confirmButton = {
                    TextButton(onClick = {
                        Utils.openUri(this, AppConfig.TG_CHANNEL_URL)
                        dismissTelegramPrompt()
                    }) { Text(stringResource(R.string.dicode_channel_join)) }
                },
                dismissButton = {
                    TextButton(onClick = ::dismissTelegramPrompt) { Text(stringResource(R.string.dicode_channel_later)) }
                }
            )
        }
    }

    private fun shareToClipboard(guid: String): Boolean =
        AngConfigManager.share2Clipboard(this, guid) == 0

    private fun shareFullContentAsync(guid: String) {
        lifecycleScope.launch(Dispatchers.IO) {
            val result = AngConfigManager.shareFullContent2Clipboard(this@MainActivity, guid)
            withContext(Dispatchers.Main) {
                if (result == 0) toastSuccess(R.string.toast_success)
                else toastError(R.string.toast_failure)
            }
        }
    }

    private fun navigateTo(destination: MainDestination) {
        val intent = when (destination) {
            MainDestination.Modules -> Intent(this, com.v2ray.ang.ui.modules.ModulesActivity::class.java)
            MainDestination.ServerPool -> Intent(this, com.v2ray.ang.ui.serverpool.ServerPoolActivity::class.java)
            MainDestination.Subscriptions -> Intent(this, SubSettingActivity::class.java)
            MainDestination.PerAppProxy -> Intent(this, PerAppProxyActivity::class.java)
            MainDestination.DomainFilter -> Intent(this, DomainFilterActivity::class.java)
            MainDestination.TrafficReport -> Intent(this, com.v2ray.ang.ui.traffic.TrafficReportActivity::class.java)
            MainDestination.Routing -> Intent(this, RoutingSettingActivity::class.java)
            MainDestination.UserAssets -> Intent(this, UserAssetActivity::class.java)
            MainDestination.Settings -> Intent(this, SettingsActivity::class.java)
            MainDestination.Logcat -> Intent(this, LogcatActivity::class.java)
            MainDestination.CheckUpdate -> Intent(this, CheckUpdateActivity::class.java)
            MainDestination.BackupRestore -> Intent(this, BackupActivity::class.java)
            MainDestination.About -> Intent(this, AboutActivity::class.java)
            MainDestination.Promotion -> {
                Utils.openUri(
                    this,
                    "${Utils.decode(AppConfig.APP_PROMOTION_URL)}?t=${System.currentTimeMillis()}"
                )
                return
            }
        }
        settingsActivityLauncher.launch(intent)
    }

    private fun handleFabAction() {
        if (mainViewModel.uiState.value.let { it.isRunning || it.status is MainStatus.Connecting || it.isSmartConnecting }) {
            mainViewModel.cancelAllPing()
            LauncherManager.stopService(this)
            // A service whose process died takes no stop and answers nothing; asking for its state right
            // after lets that silence show the screen as stopped instead of leaving it connected.
            mainViewModel.onAction(MainAction.RefreshServiceState)
        } else {
            requestServiceStart()
        }
    }

    private fun requestServiceStart() {
        vpnPermissionRequestVersion = LauncherManager.beginConnectionRequest()
        if (!SettingsManager.isVpnMode()) {
            startV2Ray()
            return
        }
        val intent = ShortcutVpnConsent.prepare(this)
        if (intent == null) startV2Ray() else requestVpnPermission.launch(intent)
    }

    private fun handleLayoutTestClick() {
        if (mainViewModel.uiState.value.isRunning) {
            mainViewModel.testCurrentServerRealPing()
        } else {
            // Location beta is useful on a fresh launch too: start the selected
            // TUN route, then run the real endpoint/IP probe once the service is up.
            requestServiceStart()
            lifecycleScope.launch {
                withTimeoutOrNull(15_000) {
                    while (!mainViewModel.uiState.value.isRunning) delay(100)
                }
                if (mainViewModel.uiState.value.isRunning) {
                    mainViewModel.testCurrentServerRealPing()
                }
            }
        }
    }

    private fun startV2Ray() {
        if (mainViewModel.uiState.value.selectedGuid.isNullOrEmpty()) {
            toast(R.string.title_file_chooser)
            return
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.CINNAMON_BUN
        ) {
            checkAndRequestPermission(PermissionType.ACCESS_LOCAL_NETWORK) {}
        }
        val requestVersion = LauncherManager.connectionRequestVersion()
        mainViewModel.prepareAetherConnection {
            if (LauncherManager.isConnectionRequestCurrent(requestVersion)) LauncherManager.startService(this, requestVersion = requestVersion)
        }
    }

    private fun importManually(createConfigType: Int) {
        val intent = when (createConfigType) {
            EConfigType.POLICYGROUP.value -> Intent(this, ServerGroupActivity::class.java)
            EConfigType.PROXYCHAIN.value -> Intent(this, ServerProxyChainActivity::class.java)
            EConfigType.VMESS.value -> Intent(this, ServerVmessActivity::class.java)
            EConfigType.VLESS.value -> Intent(this, ServerVlessActivity::class.java)
            EConfigType.SHADOWSOCKS.value -> Intent(this, ServerShadowsocksActivity::class.java)
            EConfigType.SOCKS.value -> Intent(this, ServerSocksActivity::class.java)
            EConfigType.HTTP.value -> Intent(this, ServerHttpActivity::class.java)
            EConfigType.TROJAN.value -> Intent(this, ServerTrojanActivity::class.java)
            EConfigType.WIREGUARD.value -> Intent(this, ServerWireguardActivity::class.java)
            EConfigType.HYSTERIA2.value -> Intent(this, ServerHysteria2Activity::class.java)
            EConfigType.AETHER.value -> Intent(this, ServerAetherActivity::class.java)
            else -> Intent(this, ServerHttpActivity::class.java).apply {
                putExtra("createConfigType", createConfigType)
            }
        }.apply {
            putExtra("subscriptionId", mainViewModel.uiState.value.selectedGroupId)
        }
        profileEditorLauncher.launch(intent)
    }

    private fun importQRcode() {
        launchQRCodeScanner { scanResult ->
            if (scanResult != null) {
                mainViewModel.onAction(MainAction.ImportBatchConfig(scanResult))
            }
        }
    }

    private fun importClipboard() {
        try {
            val text = Utils.getClipboard(this)
            mainViewModel.onAction(MainAction.ImportBatchConfig(text))
        } catch (e: Exception) {
            LogUtil.e(AppConfig.TAG, "Failed to import config from clipboard", e)
        }
    }

    private fun importConfigLocal() {
        launchFileChooser { uri ->
            if (uri == null) return@launchFileChooser
            try {
                contentResolver.openInputStream(uri)?.bufferedReader()?.use { reader ->
                    mainViewModel.onAction(MainAction.ImportBatchConfig(reader.readText()))
                }
            } catch (e: Exception) {
                LogUtil.e(AppConfig.TAG, "Failed to read content from URI", e)
            }
        }
    }

    private fun editServer(guid: String, profile: ProfileItem) {
        val activityClass = when (profile.configType) {
            EConfigType.CUSTOM -> ServerCustomConfigActivity::class.java
            EConfigType.POLICYGROUP -> ServerGroupActivity::class.java
            EConfigType.PROXYCHAIN -> ServerProxyChainActivity::class.java
            EConfigType.VMESS -> ServerVmessActivity::class.java
            EConfigType.VLESS -> ServerVlessActivity::class.java
            EConfigType.SHADOWSOCKS -> ServerShadowsocksActivity::class.java
            EConfigType.SOCKS -> ServerSocksActivity::class.java
            EConfigType.HTTP -> ServerHttpActivity::class.java
            EConfigType.TROJAN -> ServerTrojanActivity::class.java
            EConfigType.WIREGUARD -> ServerWireguardActivity::class.java
            EConfigType.HYSTERIA2 -> ServerHysteria2Activity::class.java
            EConfigType.AETHER -> ServerAetherActivity::class.java
            else -> ServerHttpActivity::class.java
        }
        val intent = Intent(this, activityClass).apply {
            putExtra("guid", guid)
            putExtra("isRunning", mainViewModel.uiState.value.isRunning)
            putExtra("createConfigType", profile.configType.value)
            putExtra("subscriptionId", mainViewModel.uiState.value.selectedGroupId)
        }
        profileEditorLauncher.launch(intent)
    }

    private fun setSelectServer(guid: String) {
        val selected = mainViewModel.uiState.value.selectedGuid
        mainViewModel.updateSelectedGuid(guid)
        val node = com.v2ray.ang.handler.MmkvManager.decodeServerConfig(guid)
        val managedFox = com.v2ray.ang.core.FoxAccounts.profile(node) != null ||
            com.v2ray.ang.handler.MmkvManager.decodeServerRaw(guid)?.let { com.v2ray.ang.core.FoxAccounts.profile(it) } != null
        if (managedFox && (guid != selected || !com.v2ray.ang.core.CoreServiceManager.isServiceRunning())) {
            LauncherManager.restartServiceOrStart(this, ::requestServiceStart)
        } else if (guid != selected) {
            LauncherManager.restartService(this)
        }
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent): Boolean {
        if (keyCode == KeyEvent.KEYCODE_BUTTON_B) {
            // Let the visible drawer/dialog consume gamepad BACK before the main task is backgrounded.
            onBackPressedDispatcher.onBackPressed()
            return true
        }
        return super.onKeyDown(keyCode, event)
    }
}
