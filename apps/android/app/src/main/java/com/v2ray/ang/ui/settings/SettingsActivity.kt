package com.v2ray.ang.ui.settings

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.activity.viewModels
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.relocation.BringIntoViewRequester
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import com.v2ray.ang.ui.compose.AppScaffold as Scaffold
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.res.stringArrayResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import com.v2ray.ang.AppConfig
import com.v2ray.ang.AppConfig.VPN
import com.v2ray.ang.R
import com.v2ray.ang.extension.toastError
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.MmkvManager.rememberMmkvBool
import com.v2ray.ang.handler.MmkvManager.rememberMmkvString
import com.v2ray.ang.handler.SettingsChangeManager
import com.v2ray.ang.root.RootManager
import com.v2ray.ang.ui.base.BaseComponentActivity
import com.v2ray.ang.ui.compose.AppTopBar
import com.v2ray.ang.ui.compose.CollapsiblePreferenceGroupHeader
import com.v2ray.ang.ui.compose.NavigationBarsSpacer
import com.v2ray.ang.ui.compose.SettingsEditItem
import com.v2ray.ang.ui.compose.SettingsLanguageItem
import com.v2ray.ang.ui.compose.SettingsListItem
import com.v2ray.ang.ui.compose.SettingsMenuItem
import com.v2ray.ang.ui.compose.SettingsSwitchItem
import com.v2ray.ang.ui.compose.GlassScene
import com.v2ray.ang.ui.compose.ThemeManager
import com.v2ray.ang.core.AndroidManagedModules.Module
import com.v2ray.ang.core.ModulePreferenceRecord
import com.v2ray.ang.ui.compose.verticalScrollbar
import com.v2ray.ang.util.LogUtil
import com.v2ray.ang.util.Utils
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

class SettingsActivity : BaseComponentActivity() {

    private val viewModel: SettingsViewModel by viewModels()

    companion object {
        private const val EXTRA_VPN_LAN_SETTINGS = "open_vpn_lan_settings"

        internal fun vpnLanSettingsIntent(context: Context): Intent =
            Intent(context, SettingsActivity::class.java).putExtra(EXTRA_VPN_LAN_SETTINGS, true)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.RESUMED) {
                viewModel.refreshSystemVpnSettingsAvailability()
            }
        }
    }

    private fun openSystemVpnSettings() {
        try {
            startActivity(Intent(Settings.ACTION_VPN_SETTINGS))
        } catch (error: ActivityNotFoundException) {
            reportSystemVpnSettingsFailure(error)
        } catch (error: SecurityException) {
            reportSystemVpnSettingsFailure(error)
        }
    }

    private fun reportSystemVpnSettingsFailure(error: RuntimeException) {
        LogUtil.e(AppConfig.TAG, "Cannot open system VPN settings", error)
        toastError(R.string.toast_system_vpn_settings_unavailable)
    }

    @Composable
    override fun ScreenContent() {
        SettingsScreen(
            viewModel = viewModel,
            onBackClick = { finish() },
            onModeHelpClicked = { Utils.openUri(this, AppConfig.APP_WIKI_MODE) },
            onSystemVpnSettingsClicked = ::openSystemVpnSettings,
            openVpnLanSettings = intent.getBooleanExtra(EXTRA_VPN_LAN_SETTINGS, false),
        )
    }
}

private enum class SettingsCategory { Index, Basic, Advanced }

@OptIn(ExperimentalMaterial3Api::class, ExperimentalFoundationApi::class)
@Composable
fun SettingsScreen(
    viewModel: SettingsViewModel,
    onBackClick: () -> Unit,
    onModeHelpClicked: () -> Unit,
    onSystemVpnSettingsClicked: () -> Unit,
    openVpnLanSettings: Boolean = false,
) {
    var category by rememberSaveable {
        mutableStateOf(if (openVpnLanSettings) SettingsCategory.Advanced else SettingsCategory.Index)
    }
    val vpnLanRequester = remember { BringIntoViewRequester() }
    var jumpToVpnLan by rememberSaveable { mutableStateOf(openVpnLanSettings) }
    var vpnLanLaidOut by remember { mutableStateOf(false) }
    LaunchedEffect(jumpToVpnLan, vpnLanLaidOut, category) {
        if (jumpToVpnLan && vpnLanLaidOut && category == SettingsCategory.Advanced) {
            vpnLanRequester.bringIntoView()
            jumpToVpnLan = false
        }
    }
    val indexScroll = rememberScrollState()
    val basicScroll = rememberScrollState()
    val advancedScroll = rememberScrollState()
    val scrollState = when (category) {
        SettingsCategory.Index -> indexScroll
        SettingsCategory.Basic -> basicScroll
        SettingsCategory.Advanced -> advancedScroll
    }
    val navigateBack: () -> Unit = {
        if (category == SettingsCategory.Index) onBackClick()
        else category = SettingsCategory.Index
    }
    BackHandler(enabled = category != SettingsCategory.Index, onBack = navigateBack)
    val isLoading by viewModel.isLoading.collectAsStateWithLifecycle()
    val systemVpnSettingsAvailable by viewModel.systemVpnSettingsAvailable.collectAsStateWithLifecycle()
    val aetherListenPort by viewModel.aetherListenPort.collectAsStateWithLifecycle()
    var uiSettingsExpanded by rememberSaveable { mutableStateOf(true) }
    var everydaySettingsExpanded by rememberSaveable { mutableStateOf(true) }
    var connectionAutomationExpanded by rememberSaveable { mutableStateOf(false) }
    var vpnSettingsExpanded by rememberSaveable { mutableStateOf(openVpnLanSettings) }
    var coreSettingsExpanded by rememberSaveable { mutableStateOf(false) }
    var muxSettingsExpanded by rememberSaveable { mutableStateOf(false) }
    var observatorySettingsExpanded by rememberSaveable { mutableStateOf(false) }
    var advancedSettingsExpanded by rememberSaveable { mutableStateOf(false) }
    var modeSettingsExpanded by rememberSaveable { mutableStateOf(false) }

    var localDns by rememberMmkvBool(AppConfig.PREF_LOCAL_DNS_ENABLED, true)
    var fakeDns by rememberMmkvBool(AppConfig.PREF_FAKE_DNS_ENABLED, true)
    var appendHttpProxy by rememberMmkvBool(AppConfig.PREF_APPEND_HTTP_PROXY, false)
    var vpnDns by rememberMmkvString(AppConfig.PREF_VPN_DNS, "")
    var vpnBypassLan by rememberMmkvString(AppConfig.PREF_VPN_BYPASS_LAN, AppConfig.DEFAULT_VPN_BYPASS_LAN)
    var vpnInterfaceAddress by rememberMmkvString(AppConfig.PREF_VPN_INTERFACE_ADDRESS_CONFIG_INDEX, "0")
    var vpnMtu by rememberMmkvString(AppConfig.PREF_VPN_MTU, "")

    var mux by rememberMmkvBool(AppConfig.PREF_MUX_ENABLED, false)
    var muxConcurrency by rememberMmkvString(AppConfig.PREF_MUX_CONCURRENCY, "8")
    var muxXudpConcurrency by rememberMmkvString(AppConfig.PREF_MUX_XUDP_CONCURRENCY, AppConfig.DEFAULT_MUX_XUDP_CONCURRENCY)
    var muxXudpQuic by rememberMmkvString(AppConfig.PREF_MUX_XUDP_QUIC, "reject")

    var observatoryLeastPingInterval by rememberMmkvString(AppConfig.PREF_OBSERVATORY_LEAST_PING_INTERVAL, AppConfig.OBSERVATORY_LEAST_PING_INTERVAL)
    var observatoryLeastLoadInterval by rememberMmkvString(AppConfig.PREF_OBSERVATORY_LEAST_LOAD_INTERVAL, AppConfig.OBSERVATORY_LEAST_LOAD_INTERVAL)
    var observatoryLeastLoadMethod by rememberMmkvString(AppConfig.PREF_OBSERVATORY_LEAST_LOAD_METHOD, AppConfig.OBSERVATORY_LEAST_LOAD_METHOD)
    var observatoryLeastLoadSampling by rememberMmkvString(AppConfig.PREF_OBSERVATORY_LEAST_LOAD_SAMPLING, AppConfig.OBSERVATORY_LEAST_LOAD_SAMPLING)
    var observatoryLeastLoadTimeout by rememberMmkvString(AppConfig.PREF_OBSERVATORY_LEAST_LOAD_TIMEOUT, AppConfig.OBSERVATORY_LEAST_LOAD_TIMEOUT)

    var mode by rememberMmkvString(AppConfig.PREF_MODE, VPN)
    var enableRootMode by rememberMmkvBool(AppConfig.PREF_ROOT_MODE_ENABLE, false)
    var lanSharing by rememberMmkvBool(AppConfig.PREF_ROOT_LAN_SHARING, false)

    var hevTunLogLevel by rememberMmkvString(AppConfig.PREF_HEV_TUNNEL_LOGLEVEL, AppConfig.DEFAULT_HEV_TUNNEL_LOGLEVEL)
    var hevTunRwTimeout by rememberMmkvString(AppConfig.PREF_HEV_TUNNEL_RW_TIMEOUT, "")
    var useHevTun by rememberMmkvBool(AppConfig.PREF_USE_HEV_TUNNEL, true)

    var enableLocalProxy by rememberMmkvBool(AppConfig.PREF_ENABLE_LOCAL_PROXY, true)
    var socksPort by rememberMmkvString(AppConfig.PREF_SOCKS_PORT, "")
    var dynamicSocksPort by rememberMmkvBool(AppConfig.PREF_DYNAMIC_SOCKS_PORT, false)
    var socksUsername by rememberMmkvString(AppConfig.PREF_SOCKS_USERNAME, "")
    var socksPassword by rememberMmkvString(AppConfig.PREF_SOCKS_PASSWORD, "")
    var socksEnableUdp by rememberMmkvBool(AppConfig.PREF_SOCKS_ENABLE_UDP, AppConfig.DEFAULT_SOCKS_ENABLE_UDP)
    var proxySharing by rememberMmkvBool(AppConfig.PREF_PROXY_SHARING, false)

    var aetherAuto by rememberMmkvBool(AppConfig.PREF_DICODE_AETHER_AUTO, false)
    var aetherBest by rememberMmkvBool(AppConfig.PREF_DICODE_AETHER_BEST, false)
    var defaultAutoTest by rememberMmkvBool(AppConfig.PREF_DICODE_AUTO_TEST, true)
    val moduleScope = rememberCoroutineScope()
    var moduleSnapshot by remember { mutableStateOf<ModulePreferenceRecord?>(null) }
    var moduleSaving by remember { mutableStateOf(false) }
    val moduleFeedbackContext = LocalContext.current
    LaunchedEffect(Unit) {
        moduleSnapshot = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
    }
    var sniBypass by rememberMmkvBool(AppConfig.PREF_DICODE_SNI_BYPASS, false)
    var confirmRemove by rememberMmkvBool(AppConfig.PREF_CONFIRM_REMOVE, false)
    var doubleColumnDisplay by rememberMmkvBool(AppConfig.PREF_DOUBLE_COLUMN_DISPLAY, false)
    var groupAllDisplay by rememberMmkvBool(AppConfig.PREF_GROUP_ALL_DISPLAY, true)
    var language by remember {
        mutableStateOf(
            MmkvManager.decodeSettingsString(AppConfig.PREF_LANGUAGE, "fa") ?: "fa"
        )
    }
    var uiModeNight by rememberMmkvString(AppConfig.PREF_UI_MODE_NIGHT, "0")

    var ipv6Enabled by rememberMmkvBool(AppConfig.PREF_IPV6_ENABLED, false)
    var preferIpv6 by rememberMmkvBool(AppConfig.PREF_PREFER_IPV6, false)
    var sniffingEnabled by rememberMmkvBool(AppConfig.PREF_SNIFFING_ENABLED, true)
    var routeOnlyEnabled by rememberMmkvBool(AppConfig.PREF_ROUTE_ONLY_ENABLED, false)
    var remoteDns by rememberMmkvString(AppConfig.PREF_REMOTE_DNS, "")
    var domesticDns by rememberMmkvString(AppConfig.PREF_DOMESTIC_DNS, "")
    var dnsHosts by rememberMmkvString(AppConfig.PREF_DNS_HOSTS, "")
    var coreLogLevel by rememberMmkvString(AppConfig.PREF_LOGLEVEL, "warning")
    var outboundResolveMethod by rememberMmkvString(AppConfig.PREF_OUTBOUND_DOMAIN_RESOLVE_METHOD, AppConfig.DEFAULT_OUTBOUND_DOMAIN_RESOLVE_METHOD)

    var isBooted by rememberMmkvBool(AppConfig.PREF_IS_BOOTED, false)
    var delayTestUrl by rememberMmkvString(AppConfig.PREF_DELAY_TEST_URL, "")
    var realPingConcurrency by rememberMmkvString(AppConfig.PREF_REAL_PING_CONCURRENCY, "16")
    var ipApiUrl by rememberMmkvString(AppConfig.PREF_IP_API_URL, "")
    var domainFilterMode by rememberMmkvString(AppConfig.PREF_DOMAIN_FILTER_MODE, "off")
    var domainFilterList by rememberMmkvString(AppConfig.PREF_DOMAIN_FILTER_LIST, "")

    val isVpn = mode == VPN
    val hevTunEnabled = isVpn && useHevTun
    val localProxyForced = hevTunEnabled
    val effectiveLocalProxy = enableLocalProxy || localProxyForced
    val muxXudpConcurrencyInt = muxXudpConcurrency.toIntOrNull() ?: AppConfig.DEFAULT_MUX_XUDP_CONCURRENCY.toInt()

    val uiModeNightEntries = stringArrayResource(R.array.ui_mode_night).toList()
    val uiModeNightValues = stringArrayResource(R.array.ui_mode_night_value).toList()
    val bypassLanEntries = stringArrayResource(R.array.vpn_bypass_lan).toList()
    val bypassLanValues = stringArrayResource(R.array.vpn_bypass_lan_value).toList()
    val interfaceAddrEntries = stringArrayResource(R.array.vpn_interface_address).toList()
    val interfaceAddrValues = stringArrayResource(R.array.vpn_interface_address_value).toList()
    val hevLogEntries = stringArrayResource(R.array.hev_tunnel_loglevel).toList()
    val hevLogValues = stringArrayResource(R.array.hev_tunnel_loglevel).toList()
    val coreLogLevelEntries = stringArrayResource(R.array.core_loglevel).toList()
    val coreLogLevelValues = stringArrayResource(R.array.core_loglevel).toList()
    val outboundResolveEntries = stringArrayResource(R.array.outbound_domain_resolve_method).toList()
    val outboundResolveValues = stringArrayResource(R.array.outbound_domain_resolve_method_value).toList()
    val xudpQuicEntries = stringArrayResource(R.array.mux_xudp_quic_entries).toList()
    val xudpQuicValues = stringArrayResource(R.array.mux_xudp_quic_value).toList()
    val observatoryLeastLoadMethodEntries = stringArrayResource(R.array.observatory_least_load_method).toList()
    val observatoryLeastLoadMethodValues = stringArrayResource(R.array.observatory_least_load_method).toList()
    val modeEntries = stringArrayResource(R.array.mode_entries).toList()
    val modeValues = stringArrayResource(R.array.mode_value).toList()
    val domainFilterModeEntries = stringArrayResource(R.array.domain_filter_mode_entries).toList()
    val domainFilterModeValues = stringArrayResource(R.array.domain_filter_mode_values).toList()

    Scaffold(
        contentWindowInsets = WindowInsets(0),
        topBar = {
            AppTopBar(
                title = stringResource(when (category) {
                    SettingsCategory.Index -> R.string.title_settings
                    SettingsCategory.Basic -> R.string.dicode_settings_basic
                    SettingsCategory.Advanced -> R.string.dicode_settings_advanced
                }),
                onBackClick = navigateBack,
                isLoading = isLoading
            )
        }
    ) { innerPadding ->
        Column(
            modifier = Modifier
                .fillMaxSize()
                .padding(innerPadding)
                .verticalScrollbar(scrollState)
                .verticalScroll(scrollState)
        ) {
            when (category) {
                SettingsCategory.Index -> {
                    Text(
                        text = stringResource(R.string.dicode_settings_choose),
                        color = MaterialTheme.colorScheme.onSurface,
                        style = MaterialTheme.typography.titleLarge,
                        modifier = Modifier.padding(start = 16.dp, top = 20.dp, end = 16.dp, bottom = 8.dp)
                            .semantics { heading() }
                    )
                    SettingsMenuItem(
                        title = stringResource(R.string.dicode_settings_basic),
                        subtitle = stringResource(R.string.dicode_settings_basic_summary),
                        onClick = { category = SettingsCategory.Basic }
                    )
                    SettingsMenuItem(
                        title = stringResource(R.string.dicode_settings_advanced),
                        subtitle = stringResource(R.string.dicode_settings_advanced_summary),
                        onClick = { category = SettingsCategory.Advanced }
                    )
                }
                SettingsCategory.Basic -> {
                    MockLocationPreference()
                    if (moduleSnapshot == null) {
                        SettingsMenuItem(
                            title = stringResource(R.string.dicode_auto_connection_check),
                            subtitle = stringResource(R.string.connection_modules_unavailable),
                            onClick = {
                                if (!moduleSaving) {
                                    moduleSaving = true
                                    moduleScope.launch {
                                        try {
                                            moduleSnapshot = withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                                        } finally { moduleSaving = false }
                                    }
                                }
                            },
                        )
                    } else SettingsSwitchItem(
                        title = stringResource(R.string.dicode_auto_connection_check),
                        summary = stringResource(R.string.dicode_auto_connection_check_summary),
                        checked = moduleSnapshot?.values?.postConnectCheck == true,
                        enabled = moduleSnapshot != null && !moduleSaving,
                        onCheckedChange = { enabled ->
                            val expected = moduleSnapshot
                            if (expected != null && !moduleSaving) {
                                moduleSaving = true
                                moduleScope.launch {
                                    try {
                                        val result = withContext(Dispatchers.IO) {
                                            MmkvManager.updateModulePreferences(mapOf(Module.PostConnectCheck to enabled), expected)
                                        }
                                        moduleSnapshot = result ?: withContext(Dispatchers.IO) { MmkvManager.readModulePreferences(300) }
                                        if (result == null) moduleFeedbackContext.toastError(R.string.connection_modules_save_failed)
                                    } finally {
                                        moduleSaving = false
                                    }
                                }
                            }
                        },
                    )
                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_ui_settings),
                        expanded = uiSettingsExpanded,
                        onExpandedChange = { uiSettingsExpanded = it }
                    )
                    if (uiSettingsExpanded) {
                        val appearance = ThemeManager.appearanceStyle.collectAsState().value
                        SettingsListItem(
                            title = stringResource(R.string.dicode_glass_scene_title),
                            entries = GlassScene.entries.map { stringResource(it.title) },
                            values = GlassScene.entries.map { it.key },
                            selectedValue = appearance.key,
                            onSelected = { ThemeManager.setGlassScene(GlassScene.fromStored(it)) },
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_double_column_display),
                            summary = stringResource(R.string.summary_pref_double_column_display),
                            checked = doubleColumnDisplay,
                            onCheckedChange = {
                                doubleColumnDisplay = it
                                SettingsChangeManager.makeSetupGroupTab()
                            }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_group_all_display),
                            summary = stringResource(R.string.summary_pref_group_all_display),
                            checked = groupAllDisplay,
                            onCheckedChange = {
                                groupAllDisplay = it
                                SettingsChangeManager.makeSetupGroupTab()
                            }
                        )
                        SettingsLanguageItem(
                            selectedValue = language,
                            onSelected = {
                                language = it
                                AppLocaleManager.setApplicationLanguage(it)
                            }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_ui_mode_night),
                            entries = uiModeNightEntries,
                            values = uiModeNightValues,
                            selectedValue = uiModeNight,
                            onSelected = {
                                uiModeNight = it
                                ThemeManager.setThemeMode(it)
                            }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.dicode_settings_everyday),
                        expanded = everydaySettingsExpanded,
                        onExpandedChange = { everydaySettingsExpanded = it }
                    )
                    if (everydaySettingsExpanded) {
                        SettingsSwitchItem(title = stringResource(R.string.dicode_auto_prepare), checked = defaultAutoTest, onCheckedChange = { defaultAutoTest = it })
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_confirm_remove),
                            summary = stringResource(R.string.summary_pref_confirm_remove),
                            checked = confirmRemove,
                            onCheckedChange = { confirmRemove = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_is_booted),
                            summary = stringResource(R.string.summary_pref_is_booted),
                            checked = isBooted,
                            onCheckedChange = { isBooted = it }
                        )
                        if (systemVpnSettingsAvailable) {
                            SettingsMenuItem(
                                title = stringResource(R.string.title_system_vpn_settings),
                                subtitle = stringResource(R.string.summary_system_vpn_settings),
                                onClick = onSystemVpnSettingsClicked
                            )
                        }
                    }
                }
                SettingsCategory.Advanced -> {
                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.dicode_settings_connection_automation),
                        expanded = connectionAutomationExpanded,
                        onExpandedChange = { connectionAutomationExpanded = it }
                    )
                    if (connectionAutomationExpanded) {
                        SettingsSwitchItem(title = stringResource(R.string.dicode_aether_auto), checked = aetherAuto, onCheckedChange = { aetherAuto = it })
                        SettingsSwitchItem(title = stringResource(R.string.dicode_aether_best), checked = aetherBest, onCheckedChange = { aetherBest = it })
                        SettingsSwitchItem(title = stringResource(R.string.dicode_sni_bypass), checked = sniBypass, onCheckedChange = { sniBypass = it })
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_vpn_settings),
                        expanded = vpnSettingsExpanded,
                        onExpandedChange = { vpnSettingsExpanded = it }
                    )
                    if (vpnSettingsExpanded) {
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_ipv6_enabled),
                            summary = stringResource(R.string.summary_pref_ipv6_enabled),
                            checked = ipv6Enabled,
                            onCheckedChange = { ipv6Enabled = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_prefer_ipv6),
                            summary = stringResource(R.string.summary_pref_prefer_ipv6),
                            checked = preferIpv6,
                            onCheckedChange = { preferIpv6 = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_local_dns_enabled),
                            summary = stringResource(R.string.summary_pref_local_dns_enabled),
                            checked = localDns,
                            enabled = isVpn,
                            onCheckedChange = { localDns = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_fake_dns_enabled),
                            summary = stringResource(R.string.summary_pref_fake_dns_enabled),
                            checked = fakeDns,
                            enabled = isVpn && localDns,
                            onCheckedChange = { fakeDns = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_vpn_dns),
                            value = vpnDns,
                            enabled = isVpn && !localDns,
                            onValueChanged = { vpnDns = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_append_http_proxy),
                            summary = stringResource(R.string.summary_pref_append_http_proxy),
                            checked = appendHttpProxy,
                            enabled = effectiveLocalProxy,
                            onCheckedChange = { appendHttpProxy = it }
                        )
                        Box(
                            Modifier.fillMaxWidth().bringIntoViewRequester(vpnLanRequester)
                                .testTag("vpn-lan-settings-target")
                                .onGloballyPositioned { if (it.size.height > 0) vpnLanLaidOut = true },
                        ) {
                            SettingsListItem(
                                title = stringResource(R.string.title_pref_vpn_bypass_lan),
                                entries = bypassLanEntries,
                                values = bypassLanValues,
                                selectedValue = vpnBypassLan,
                                enabled = isVpn,
                                onSelected = { vpnBypassLan = it }
                            )
                        }
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_vpn_interface_address),
                            entries = interfaceAddrEntries,
                            values = interfaceAddrValues,
                            selectedValue = vpnInterfaceAddress,
                            enabled = isVpn,
                            onSelected = { vpnInterfaceAddress = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_vpn_mtu),
                            value = vpnMtu,
                            enabled = isVpn,
                            keyboardNumber = true,
                            onValueChanged = { vpnMtu = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_use_hev_tunnel),
                            summary = stringResource(R.string.summary_pref_use_hev_tunnel),
                            checked = useHevTun,
                            enabled = isVpn,
                            onCheckedChange = {
                                useHevTun = it
                                if (it && !enableLocalProxy) {
                                    enableLocalProxy = true
                                }
                            }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_hev_tunnel_loglevel),
                            entries = hevLogEntries,
                            values = hevLogValues,
                            selectedValue = hevTunLogLevel,
                            enabled = hevTunEnabled,
                            onSelected = { hevTunLogLevel = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_hev_tunnel_rw_timeout),
                            value = hevTunRwTimeout,
                            enabled = hevTunEnabled,
                            keyboardNumber = true,
                            onValueChanged = { hevTunRwTimeout = it }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_core_settings),
                        expanded = coreSettingsExpanded,
                        onExpandedChange = { coreSettingsExpanded = it }
                    )
                    if (coreSettingsExpanded) {
                        OptionalAndroidCores()
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_sniffing_enabled),
                            summary = stringResource(R.string.summary_pref_sniffing_enabled),
                            checked = sniffingEnabled,
                            onCheckedChange = { sniffingEnabled = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_route_only_enabled),
                            summary = stringResource(R.string.summary_pref_route_only_enabled),
                            checked = routeOnlyEnabled,
                            onCheckedChange = { routeOnlyEnabled = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_enable_local_proxy),
                            summary = stringResource(R.string.summary_pref_enable_local_proxy),
                            checked = enableLocalProxy,
                            enabled = !localProxyForced,
                            onCheckedChange = {
                                if (!localProxyForced) {
                                    enableLocalProxy = it
                                    if (!it && appendHttpProxy) {
                                        appendHttpProxy = false
                                    }
                                }
                            }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_proxy_sharing_enabled),
                            summary = stringResource(R.string.summary_pref_proxy_sharing_enabled),
                            checked = proxySharing,
                            enabled = effectiveLocalProxy,
                            onCheckedChange = { proxySharing = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_dynamic_socks_port),
                            summary = stringResource(R.string.summary_pref_dynamic_socks_port),
                            checked = dynamicSocksPort,
                            enabled = effectiveLocalProxy,
                            onCheckedChange = { dynamicSocksPort = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_socks_port),
                            value = socksPort,
                            enabled = effectiveLocalProxy && !dynamicSocksPort,
                            keyboardNumber = true,
                            onValueChanged = { socksPort = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_socks_username),
                            value = socksUsername,
                            enabled = effectiveLocalProxy,
                            onValueChanged = { socksUsername = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_socks_password),
                            value = socksPassword,
                            enabled = effectiveLocalProxy,
                            isPassword = true,
                            onValueChanged = { socksPassword = it }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_socks_enable_udp),
                            summary = stringResource(R.string.summary_pref_socks_enable_udp),
                            checked = socksEnableUdp,
                            enabled = effectiveLocalProxy,
                            onCheckedChange = { socksEnableUdp = it }
                        )
                        // PattNG: the port every Aether core listens on, the three after it taken as well; it is there with or without the local proxy.
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_aether_listen_port),
                            value = aetherListenPort,
                            keyboardNumber = true,
                            onValueChanged = viewModel::setAetherListenPort
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_remote_dns),
                            value = remoteDns,
                            onValueChanged = { remoteDns = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_domestic_dns),
                            value = domesticDns,
                            onValueChanged = { domesticDns = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_dns_hosts),
                            value = dnsHosts,
                            onValueChanged = { dnsHosts = it }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_core_loglevel),
                            entries = coreLogLevelEntries,
                            values = coreLogLevelValues,
                            selectedValue = coreLogLevel,
                            onSelected = { coreLogLevel = it }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_outbound_domain_resolve_method),
                            entries = outboundResolveEntries,
                            values = outboundResolveValues,
                            selectedValue = outboundResolveMethod,
                            onSelected = { outboundResolveMethod = it }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_mux_settings),
                        expanded = muxSettingsExpanded,
                        onExpandedChange = { muxSettingsExpanded = it }
                    )
                    if (muxSettingsExpanded) {
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_pref_mux_enabled),
                            summary = stringResource(R.string.summary_pref_mux_enabled),
                            checked = mux,
                            onCheckedChange = { mux = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_mux_concurrency),
                            value = muxConcurrency,
                            enabled = mux,
                            keyboardNumber = true,
                            onValueChanged = { muxConcurrency = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_mux_xudp_concurrency),
                            value = muxXudpConcurrency,
                            enabled = mux,
                            keyboardNumber = true,
                            onValueChanged = { muxXudpConcurrency = it }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_mux_xudp_quic),
                            entries = xudpQuicEntries,
                            values = xudpQuicValues,
                            selectedValue = muxXudpQuic,
                            enabled = mux && muxXudpConcurrencyInt >= 0,
                            onSelected = { muxXudpQuic = it }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_observatory_settings),
                        expanded = observatorySettingsExpanded,
                        onExpandedChange = { observatorySettingsExpanded = it }
                    )
                    if (observatorySettingsExpanded) {
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_observatory_least_ping_interval),
                            value = observatoryLeastPingInterval,
                            onValueChanged = {
                                viewModel.validateObservatoryDuration(it)?.let { value ->
                                    observatoryLeastPingInterval = value
                                }
                            }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_observatory_least_load_interval),
                            value = observatoryLeastLoadInterval,
                            onValueChanged = {
                                viewModel.validateObservatoryDuration(it)?.let { value ->
                                    observatoryLeastLoadInterval = value
                                }
                            }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_observatory_least_load_method),
                            entries = observatoryLeastLoadMethodEntries,
                            values = observatoryLeastLoadMethodValues,
                            selectedValue = observatoryLeastLoadMethod,
                            onSelected = { observatoryLeastLoadMethod = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_observatory_least_load_sampling),
                            value = observatoryLeastLoadSampling,
                            keyboardNumber = true,
                            onValueChanged = {
                                viewModel.validateObservatorySampling(it)?.let { value ->
                                    observatoryLeastLoadSampling = value
                                }
                            }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_observatory_least_load_timeout),
                            value = observatoryLeastLoadTimeout,
                            onValueChanged = {
                                viewModel.validateObservatoryDuration(it)?.let { value ->
                                    observatoryLeastLoadTimeout = value
                                }
                            }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.dicode_settings_tests_filters),
                        expanded = advancedSettingsExpanded,
                        onExpandedChange = { advancedSettingsExpanded = it }
                    )
                    if (advancedSettingsExpanded) {
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_delay_test_url),
                            value = delayTestUrl,
                            onValueChanged = { delayTestUrl = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_real_ping_concurrency),
                            value = realPingConcurrency,
                            keyboardNumber = true,
                            onValueChanged = { realPingConcurrency = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_ip_api_url),
                            value = ipApiUrl,
                            onValueChanged = { ipApiUrl = it }
                        )
                        SettingsListItem(
                            title = stringResource(R.string.title_pref_domain_filter_mode),
                            entries = domainFilterModeEntries,
                            values = domainFilterModeValues,
                            selectedValue = domainFilterMode,
                            onSelected = { domainFilterMode = it }
                        )
                        SettingsEditItem(
                            title = stringResource(R.string.title_pref_domain_filter_list),
                            value = domainFilterList,
                            enabled = domainFilterMode != "off",
                            onValueChanged = { domainFilterList = it }
                        )
                    }

                    CollapsiblePreferenceGroupHeader(
                        title = stringResource(R.string.title_mode_settings),
                        expanded = modeSettingsExpanded,
                        onExpandedChange = { modeSettingsExpanded = it }
                    )
                    if (modeSettingsExpanded) {
                        SettingsListItem(
                            title = stringResource(R.string.title_mode),
                            entries = modeEntries,
                            values = modeValues,
                            selectedValue = mode,
                            onSelected = { mode = it }
                        )
                        SettingsMenuItem(
                            title = stringResource(R.string.title_mode_help),
                            onClick = onModeHelpClicked
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_root_mode_enabled),
                            summary = stringResource(R.string.summary_root_mode_enabled),
                            checked = enableRootMode,
                            onCheckedChange = { newValue ->
                                if (newValue && !RootManager.cachedRoot()) {
                                    viewModel.checkAndRequestRoot {
                                        enableRootMode = true
                                    }
                                } else {
                                    enableRootMode = newValue
                                }
                            }
                        )
                        SettingsSwitchItem(
                            title = stringResource(R.string.title_root_lan_sharing),
                            summary = stringResource(R.string.summary_root_lan_sharing),
                            checked = lanSharing,
                            onCheckedChange = { newValue ->
                                if (newValue && !RootManager.cachedRoot()) {
                                    viewModel.checkAndRequestRoot {
                                        lanSharing = true
                                    }
                                } else {
                                    lanSharing = newValue
                                }
                            }
                        )
                    }
                }
            }

            Spacer(modifier = Modifier.height(24.dp))
            NavigationBarsSpacer()
        }
    }
}
