package com.v2ray.ang.ui.main

import com.v2ray.ang.ui.compose.AppLoadingPlaceholder
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.currentStateAsState
import androidx.compose.ui.Modifier
import android.content.ClipData
import androidx.compose.ui.platform.ClipEntry
import androidx.compose.ui.platform.LocalClipboard
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalUriHandler
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.window.DialogProperties
import com.v2ray.ang.R
import com.v2ray.ang.ui.compose.GlassDropdownMenu
import com.v2ray.ang.ui.compose.LocalGlassAppearance
import com.v2ray.ang.ui.compose.GlassBackdrop
import com.v2ray.ang.ui.compose.glassPanel
import androidx.compose.ui.graphics.Color
import com.v2ray.ang.core.FoxAccount
import com.v2ray.ang.core.FoxAccounts
import com.v2ray.ang.core.FoxLiveSession
import com.v2ray.ang.core.FoxAutomaticWarpActivation
import com.v2ray.ang.core.FoxTelecomTransport
import com.v2ray.ang.core.FoxWarpInstall
import com.v2ray.ang.core.FoxWarpPreVpnGate
import com.v2ray.ang.core.FoxError
import com.v2ray.ang.core.FoxQuota
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.coroutines.launch
import java.text.DateFormat
import java.util.Date

@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun FoxScreen(isRunning: Boolean, onDismiss: () -> Unit, onChanged: () -> Unit, onConnect: (String) -> Unit, isConnecting: Boolean = false, onDisconnect: () -> Unit = {}, selectedGuid: String? = null) {
    val clipboard = LocalClipboard.current
    val context = LocalContext.current
    val uriHandler = LocalUriHandler.current
    val tutorialUnavailable = stringResource(R.string.fox_setup_video_unavailable)
    val scope = rememberCoroutineScope()
    val lifecycleState by LocalLifecycleOwner.current.lifecycle.currentStateAsState()
    val panelVisible = lifecycleState.isAtLeast(Lifecycle.State.STARTED)
    var accounts by remember { mutableStateOf<List<FoxAccount>>(emptyList()) }
    var selected by remember { mutableStateOf<String?>(null) }
    var liveSession by remember { mutableStateOf<FoxLiveSession?>(null) }
    var sessionRead by remember { mutableStateOf(false) }
    var country by remember { mutableStateOf("REC") }
    val locationCache = remember { context.getSharedPreferences("fox-locations", android.content.Context.MODE_PRIVATE) }
    var countries by remember { mutableStateOf((listOf("REC") + locationCache.getString("codes", "").orEmpty().split(',').filter { it.length == 2 } + runCatching { context.assets.open("fox-countries.json").bufferedReader().use { org.json.JSONArray(it.readText()) }.let { a -> (0 until a.length()).map { a.getString(it) } } }.getOrDefault(emptyList())).distinct()) }
    var warpAvailable by remember { mutableStateOf(false) }
    var bundledWarpAvailable by remember { mutableStateOf(false) }
    var bundledWarpChaining by remember { mutableStateOf(FoxTelecomTransport.isWarpChainingEnabled()) }
    var warpNeedsPreparation by remember { mutableStateOf(false) }
    var warpPreparing by remember { mutableStateOf(false) }
    var verifiedWarpPresentation by remember { mutableStateOf(FoxEntryPresentation.Idle) }
    var warpEnabled by remember { mutableStateOf(false) }
    var savingWarpOption by remember { mutableStateOf(false) }
    var warpLocationsRevision by remember { mutableIntStateOf(0) }
    var expandedAccounts by remember { mutableStateOf(false) }
    var expandedCountries by remember { mutableStateOf(false) }
    var tab by rememberSaveable { mutableIntStateOf(0) }
    val connectionScroll = rememberScrollState()
    val accountScroll = rememberScrollState()
    var adding by remember { mutableStateOf(false) }
    var browserLogin by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("") }; var busy by remember { mutableStateOf(false) }
    val current = accounts.firstOrNull { it.id == selected }
    val locale = LocalConfiguration.current.locales[0] ?: java.util.Locale.ROOT
    val recommended = stringResource(R.string.fox_recommended)
    fun countryLabel(value: String) = if (value == "REC") recommended
    else java.util.Locale.forLanguageTag("und-$value").getDisplayCountry(locale) + " · " + value
    val signIn = adding || current == null
    val pending = !adding && current?.pending == true
    val ready = current != null && !current.pending
    val pendingAccountId = remember(selectedGuid, isConnecting) {
        if (isConnecting) runCatching { FoxAccounts.resolveProfile(context, com.v2ray.ang.handler.MmkvManager.decodeServerConfig(selectedGuid.orEmpty()))?.accountId }.getOrNull() else null
    }
    val activeFox = isRunning && liveSession != null
    val pendingFox = isConnecting && !activeFox && pendingAccountId != null
    val waiting = stringResource(R.string.fox_waiting)
    val verified = stringResource(R.string.fox_synced)
    val needsCode = stringResource(R.string.fox_needs_code)
    val fa = locale.language == "fa"
    val warpPreparedMessage = stringResource(R.string.fox_auto_warp_prepared)
    val warpPrepareFailedMessage = stringResource(R.string.fox_auto_warp_prepare_failed)
    fun error(e: Exception) = if (fa && e is FoxError) when(e.code) {
        "account_not_found" -> "حساب Mozilla با این ایمیل پیدا نشد؛ ابتدا در سایت موزیلا حساب بسازید."
        "credentials" -> "ایمیل یا رمز عبور درست نیست."
        "login_required" -> "نشست موزیلا منقضی یا رد شده است؛ دوباره وارد شوید."
        "activation_required" -> "فعال‌سازی Firefox VPN رد شد؛ دوباره تلاش کنید یا وارد حساب شوید."
        "network" -> "ارتباط با سرویس برقرار نشد؛ اتصال اینترنت را بررسی کنید."
        "input" -> "اطلاعات واردشده معتبر نیست؛ ایمیل و کد تأیید را بررسی کنید."
        "quota_exceeded" -> "سهمیه یا سقف درخواست حساب تمام شده؛ زمان بازنشانی را بررسی کنید."
        "verification_required" -> "تأیید تعاملی حساب را در سایت Mozilla کامل کنید و دوباره تلاش کنید."
        "port_in_use" -> "پورت 7854 در اختیار پروکسی دیگری است؛ آن را ببندید یا کانفیگ SOCKS آن را انتخاب کنید."
        "unreachable" -> "هیچ مسیر روباه از آزمون واقعی عبور نکرد؛ اتصال مستقیم جایگزین نمی‌شود."
        else -> "عملیات روباه ناموفق بود؛ اطلاعات ورودی و اتصال را بررسی کنید."
    } else e.message.orEmpty()
    fun run(work: suspend () -> String?) {
        if (busy) return
        busy = true; status = waiting
        scope.launch {
            try {
                val id = withContext(Dispatchers.IO) { work() }
                accounts = withContext(Dispatchers.IO) { FoxAccounts.list(context) }
                selected = id ?: accounts.firstOrNull()?.id
                adding = false
                country = accounts.firstOrNull { it.id == selected }?.country ?: "REC"
                onChanged()
                status = if (accounts.firstOrNull { it.id == selected }?.pending == true) needsCode else verified
            } catch (e: Exception) {
                status = error(e)
                accounts = withContext(Dispatchers.IO) { FoxAccounts.list(context) }
                selected = selected ?: accounts.firstOrNull()?.id
                if (selected != null) adding = false
            }
            finally { busy = false }
        }
    }
    LaunchedEffect(isRunning, isConnecting, panelVisible) {
        sessionRead = false
        if (!panelVisible) return@LaunchedEffect
        if (!isRunning && !isConnecting) { liveSession = null; sessionRead = true; return@LaunchedEffect }
        while (true) {
            liveSession = withContext(Dispatchers.IO) { FoxAutomaticWarpActivation.activeSession(context) }
            sessionRead = true
            kotlinx.coroutines.delay(750)
        }
    }
    LaunchedEffect(liveSession?.accountId, tab, accounts.map { it.id }) {
        // On reopening or returning to Connection, prefer the active daemon account, not list order.
        if (tab == 0 && liveSession != null) {
            selected = FoxLiveSession.preferredAccount(accounts.map { it.id }, selected, liveSession)
            if (selected == liveSession?.accountId) country = liveSession?.country ?: "REC"
        }
    }
    LaunchedEffect(Unit) {
        try {
            accounts = withContext(Dispatchers.IO) { FoxAccounts.list(context) }
            selected = FoxLiveSession.preferredAccount(accounts.map { it.id }, selected, liveSession)
            country = accounts.firstOrNull { it.id == selected }?.country ?: "REC"
            val locations = withContext(Dispatchers.IO) {
                val response = FoxAccounts.request(context, org.json.JSONObject().put("operation", "locations"))
                FoxAutomaticWarpActivation.rememberTrustedLocations(context, response)
                response.getJSONArray("locations")
            }
            warpLocationsRevision++
            countries = (listOf("REC") + (0 until locations.length()).map { locations.getJSONObject(it).getString("country_code") }).distinct()
            locationCache.edit().putString("codes", countries.joinToString(",")).apply()
        } catch (e: Exception) { status = error(e) }
    }
    LaunchedEffect(country, warpLocationsRevision, panelVisible) {
        if (!panelVisible) return@LaunchedEffect
        warpAvailable = false
        while (true) {
            val (available, optedIn, needsPreparation, hasBundled) = withContext(Dispatchers.IO) {
                listOf(
                    FoxAutomaticWarpActivation.available(context, country),
                    FoxAutomaticWarpActivation.optedIn(context),
                    FoxWarpInstall.pinnedDigest(context) != null && !FoxAutomaticWarpActivation.validIdentity(context),
                    FoxAutomaticWarpActivation.hasBundledWarpCores(context),
                )
            }
            warpAvailable = available
            bundledWarpAvailable = hasBundled
            warpNeedsPreparation = needsPreparation
            if (!savingWarpOption) warpEnabled = optedIn
            kotlinx.coroutines.delay(60_000)
        }
    }
    LaunchedEffect(activeFox, panelVisible) {
        if (!panelVisible) return@LaunchedEffect
        verifiedWarpPresentation = FoxEntryPresentation.Idle
        if (activeFox) while (true) {
            verifiedWarpPresentation = when (withContext(Dispatchers.IO) { FoxAutomaticWarpActivation.activeRoute(context) }) {
                "fox-direct" -> FoxEntryPresentation.ConnectedDirect
                "fox-via-warp" -> FoxEntryPresentation.ConnectedWarp
                else -> FoxEntryPresentation.Idle
            }
            kotlinx.coroutines.delay(2_000)
        }
    }
    // Read quota events already written by the original helper. This does not
    // add requests to the provider or change the Fox connection engine.
    LaunchedEffect(isRunning, panelVisible) {
        if (isRunning && panelVisible) while (true) {
            // Refresh immediately on return, then retain the regular foreground cadence.
            if (!busy) runCatching { withContext(Dispatchers.IO) { FoxAccounts.list(context) } }
                .onSuccess { accounts = it }
            kotlinx.coroutines.delay(30_000)
        }
    }
    val glass = LocalGlassAppearance.current
    Dialog(onDismissRequest = onDismiss, properties = DialogProperties(usePlatformDefaultWidth = false)) {
        Surface(
            Modifier.fillMaxSize(),
            color = if (glass) Color.Transparent else MaterialTheme.colorScheme.background,
            contentColor = MaterialTheme.colorScheme.onSurface,
        ) {
            if (glass) GlassBackdrop(captureForBlur = false)
            Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
                Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp), horizontalArrangement = Arrangement.SpaceBetween) {
                    Text(stringResource(R.string.fox_title), style = MaterialTheme.typography.headlineSmall, modifier = Modifier.padding(vertical = 12.dp))
                    TextButton(onClick = onDismiss) { Text(stringResource(android.R.string.cancel)) }
                }
                SecondaryTabRow(
                    selectedTabIndex = tab,
                    containerColor = if (glass) Color.Transparent else MaterialTheme.colorScheme.surface,
                    contentColor = MaterialTheme.colorScheme.onSurface,
                ) {
                    Tab(selected = tab == 0, onClick = { tab = 0; expandedAccounts = false }, text = {
                        Text(if (fa) "اتصال و موقعیت" else "Connection & location")
                    })
                    Tab(selected = tab == 1, onClick = { tab = 1; expandedCountries = false }, text = {
                        Text(stringResource(R.string.fox_accounts))
                    })
                }
                Column(Modifier.weight(1f).fillMaxWidth().verticalScroll(if (tab == 0) connectionScroll else accountScroll).padding(20.dp), verticalArrangement = Arrangement.spacedBy(14.dp)) {
                    if (tab == 0) {

                    if (ready || activeFox || pendingFox) {
                    Button(onClick = {
                        if (activeFox || pendingFox) { onDisconnect(); return@Button }
                        val account = current ?: return@Button
                        if (busy || savingWarpOption || warpPreparing || (isRunning && !sessionRead)) return@Button
                        busy = true; status = waiting
                        scope.launch {
                            try {
                                val guid = withContext(Dispatchers.IO) { account.country = country; FoxAccounts.save(context, account); FoxAccounts.sync(context, FoxAccounts.get(context, account.id)) }
                                onChanged(); onConnect(guid)
                            } catch (e: Exception) { status = error(e) }
                            finally { busy = false }
                        }
                    }, enabled = activeFox || pendingFox || (ready && (!isRunning || sessionRead) && !busy && !savingWarpOption && !warpPreparing), modifier = Modifier.fillMaxWidth().heightIn(min = 68.dp), shape = androidx.compose.foundation.shape.RoundedCornerShape(20.dp)) {
                        Icon(painterResource(R.drawable.ic_fox_24dp), contentDescription = null, modifier = Modifier.size(28.dp))
                        Spacer(Modifier.width(12.dp))
                        if (pendingFox || busy) AppLoadingPlaceholder(Modifier.size(22.dp, 6.dp), compact = true)
                        Text(if (pendingFox) (if (fa) "در حال اتصال…" else "Connecting…") else if (activeFox) (if (fa) "متصل · قطع اتصال" else "Connected · Disconnect") else stringResource(R.string.fox_connect), style = MaterialTheme.typography.titleLarge)
                    }
                    }
                    if (ready && warpNeedsPreparation) {
                        Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                            Text(stringResource(R.string.fox_auto_warp_prepare_description), style = MaterialTheme.typography.bodyMedium)
                            OutlinedButton(
                                enabled = !isRunning && !isConnecting && !busy && !warpPreparing,
                                onClick = {
                                    warpPreparing = true
                                    scope.launch {
                                        try {
                                            val prepared = FoxWarpPreVpnGate.prepare(context)
                                            status = if (prepared) warpPreparedMessage else warpPrepareFailedMessage
                                            warpLocationsRevision++
                                        } finally { warpPreparing = false }
                                    }
                                },
                                modifier = Modifier.fillMaxWidth(),
                            ) {
                                Text(stringResource(if (warpPreparing) R.string.fox_auto_warp_preparing else R.string.fox_auto_warp_prepare))
                            }
                        }
                    }
                    if (ready) FoxAutomaticWarpCard(
                        available = warpAvailable || bundledWarpAvailable,
                        enabled = if (warpAvailable) warpEnabled else bundledWarpChaining,
                        status = verifiedWarpPresentation,
                        glass = glass,
                        onToggleForNextConnection = { enabled ->
                            if (warpAvailable) {
                                if (!savingWarpOption) {
                                    savingWarpOption = true
                                    scope.launch {
                                        try {
                                            if (withContext(Dispatchers.IO) { FoxAutomaticWarpActivation.setOptIn(context, enabled) }) {
                                                warpEnabled = enabled
                                            }
                                        } finally { savingWarpOption = false }
                                    }
                                }
                            } else {
                                FoxTelecomTransport.setWarpChainingEnabled(enabled)
                                bundledWarpChaining = enabled
                            }
                        },
                    )
                    if (ready) current.let { account ->
                        val maximum = account.info.optLong("quota_max", -1)
                        val remaining = account.info.optLong("quota_remaining", -1)
                        val unlimited = account.info.optBoolean("quota_unlimited", false)
                        if (!FoxQuota.shouldShow(maximum, remaining, unlimited)) return@let
                        val allowance = if (unlimited) null else FoxQuota.from(maximum, remaining)
                        Surface(shape = androidx.compose.foundation.shape.RoundedCornerShape(20.dp), color = if (glass) Color.Transparent else MaterialTheme.colorScheme.surfaceContainer, modifier = Modifier.fillMaxWidth().then(if (glass) Modifier.glassPanel() else Modifier)) {
                            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
                                Text(if (fa) "سهمیهٔ روباه" else "Fox allowance", style = MaterialTheme.typography.titleSmall)
                                if (allowance == null) Text(if (fa) "نامحدود" else "Unlimited", style = MaterialTheme.typography.bodySmall)
                                else {
                                    LinearProgressIndicator(progress = { allowance.fraction }, modifier = Modifier.fillMaxWidth().height(10.dp), color = if (allowance.fraction >= 0.9f) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary, trackColor = MaterialTheme.colorScheme.surfaceContainerHighest, strokeCap = androidx.compose.ui.graphics.StrokeCap.Round)
                                    FlowRow(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(16.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                                        Text((if (fa) "مصرف: " else "Used: ") + String.format(locale, "%.2f GB", allowance.used / 1e9), style = MaterialTheme.typography.bodySmall)
                                        Text((if (fa) "مانده: " else "Left: ") + String.format(locale, "%.2f / %.2f GB", allowance.remaining / 1e9, allowance.maximum / 1e9), style = MaterialTheme.typography.bodySmall)
                                    }
                                }
                            }
                        }
                    }
                    if (isRunning) SponsorBanner("fox")
                    Text(stringResource(R.string.fox_hint))
                    OutlinedButton(
                        onClick = {
                            try { uriHandler.openUri("https://youtu.be/vSVqWzmEFGI") }
                            catch (_: IllegalArgumentException) { status = tutorialUnavailable }
                            catch (_: android.content.ActivityNotFoundException) { status = tutorialUnavailable }
                        },
                        modifier = Modifier.fillMaxWidth().heightIn(min = 48.dp),
                    ) { Text(stringResource(R.string.fox_setup_video_android)) }
                    if (ready) current.let { account ->
                        val reset = account.info.optLong("quota_reset", 0)
                        if (reset in 1..253402300799L && FoxQuota.shouldShow(account.info.optLong("quota_max", -1), account.info.optLong("quota_remaining", -1), account.info.optBoolean("quota_unlimited", false))) Text((if (fa) "بازنشانی: " else "Reset: ") + foxResetDate(reset))
                    }
                    if (ready) Box {
                        OutlinedButton(onClick = { expandedCountries = true }, modifier = Modifier.fillMaxWidth(), enabled = !busy) { Text(countryLabel(country)) }
                        if (expandedCountries) {
                            val sortedCountries = remember(countries, locale) {
                                countries.sortedBy { if (it == "REC") "" else countryLabel(it) }
                            }
                            FoxCountryDialog(sortedCountries, ::countryLabel, fa,
                                onDismiss = { expandedCountries = false }, selected = country, onSelect = { value ->
                                    country = value; expandedCountries = false
                                    current.country = value
                                    FoxAccounts.save(context, current)
                                    FoxAccounts.sync(context, current)
                                })
                        }
                    }
                    if (ready) OutlinedButton(onClick = {
                        scope.launch {
                            clipboard.setClipEntry(ClipEntry(ClipData.newPlainText(null, "socks5://127.0.0.1:${com.v2ray.ang.handler.SettingsManager.getSocksPort()}#Firefox-VPN")))
                            status = if (fa) "لینک SOCKS کپی شد؛ هنگام اتصال روباه پروکسی محلی فعال است." else "SOCKS link copied; the local proxy is active while Fox is connected."
                        }
                    }, modifier = Modifier.fillMaxWidth()) { Text(if (fa) "کپی لینک SOCKS روباه" else "Copy Fox SOCKS link") }
                    Text(stringResource(R.string.fox_limits), style = MaterialTheme.typography.bodySmall, color = MaterialTheme.colorScheme.onSurfaceVariant)
                    if (!ready) {
                        Text(if (fa) "برای اتصال، یک حساب موزیلا اضافه یا تأیید کنید." else "Add or verify a Mozilla account to connect.")
                        OutlinedButton(onClick = { tab = 1 }, modifier = Modifier.fillMaxWidth()) {
                            Text(stringResource(R.string.fox_accounts))
                        }
                    }
                    } else {
                    if (accounts.isNotEmpty()) Box {
                        OutlinedButton(onClick = { expandedAccounts = true }, modifier = Modifier.fillMaxWidth(), enabled = !busy) { Text(current?.email ?: stringResource(R.string.fox_accounts)) }
                        GlassDropdownMenu(expandedAccounts, { expandedAccounts = false }) { accounts.forEach { account -> DropdownMenuItem(text = { Text(account.email) }, onClick = { selected = account.id; country = account.country; adding = false; expandedAccounts = false }) } }
                    }
                    Text(stringResource(if (signIn) R.string.fox_step_login else if (pending) R.string.fox_step_verify else R.string.fox_accounts), style = MaterialTheme.typography.titleMedium)
                    if (current != null && !adding) TextButton(onClick = { adding = true; status = "" }, enabled = !busy) { Text(stringResource(R.string.fox_add_account)) }
                    if (adding && current != null) TextButton(onClick = { adding = false }, enabled = !busy) { Text(stringResource(R.string.fox_back_accounts)) }
                    if (signIn) {
                        Text(if (fa) "ورود یا ساخت حساب و واردکردن کد تأیید را در صفحهٔ رسمی موزیلا کامل کنید." else "Complete sign-in, account creation and verification on Mozilla’s official page.")
                        Button(onClick = { browserLogin = true }, enabled = !busy, modifier = Modifier.fillMaxWidth().heightIn(min = 60.dp)) {
                            Text(if (fa) "ورود امن با مرورگر موزیلا" else "Sign in on Mozilla’s page")
                        }
                    }
                    if (ready && !adding) TextButton(onClick = { browserLogin = true }, enabled = !busy, modifier = Modifier.fillMaxWidth()) { Text(if (fa) "ورود مجدد به حساب" else "Sign in again") }
                    if (pending) {
                        Text(if (fa) "ورود قبلی را در صفحهٔ رسمی موزیلا کامل کنید." else "Complete the previous sign-in on Mozilla’s official page.")
                        Button(onClick = { browserLogin = true }, enabled = !busy) { Text(if (fa) "ادامهٔ ورود با مرورگر" else "Continue in browser") }
                    }
                    if (ready && !adding) {
                    OutlinedButton(onClick = { current.country = country; FoxAccounts.save(context, current); FoxAccounts.refresh(context, current.id, true) }, enabled = !busy, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.fox_refresh)) }
                    TextButton(onClick = { FoxAccounts.remove(context, current.id) }, enabled = !busy, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.fox_remove)) }
                    }
                    }
                    if (busy) AppLoadingPlaceholder(Modifier.fillMaxWidth())
                    if (status.isNotBlank()) Text(status, color = MaterialTheme.colorScheme.onSurface)
                }
            }
        }
    }
    if (browserLogin) FoxBrowserLogin(
        onDismiss = { browserLogin = false },
        onComplete = { id ->
            scope.launch {
                accounts = withContext(Dispatchers.IO) { FoxAccounts.list(context) }
                selected = id; country = accounts.firstOrNull { it.id == id }?.country ?: "REC"
                adding = false; browserLogin = false; tab = 0; onChanged(); status = verified
            }
        }
    )

}

private fun foxResetDate(seconds: Long): String {
    val date = java.time.Instant.ofEpochSecond(seconds).atZone(java.time.ZoneId.systemDefault()).toLocalDate()
    return com.v2ray.ang.util.FoxPersianDate.format(date.year, date.monthValue, date.dayOfMonth) + " · " + date.toString()
}
