package com.v2ray.ang.ui.shortcuts

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.net.VpnService
import android.os.Bundle
import android.widget.TextView
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.withResumed
import com.v2ray.ang.AppConfig
import com.v2ray.ang.R
import com.v2ray.ang.core.AetherTransportDiscovery
import com.v2ray.ang.core.CoreServiceManager
import com.v2ray.ang.core.FoxAccounts
import com.v2ray.ang.core.LauncherManager
import com.v2ray.ang.enums.EConfigType
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.helper.MessageHelper
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

internal enum class RouteShortcutKind(val requestCode: Int, val label: Int, val icon: Int) {
    Fox(7101, R.string.dicode_shortcut_fox, R.drawable.ic_shortcut_fox),
    LastSuccessful(7102, R.string.dicode_shortcut_last_successful, R.drawable.ic_shortcut_last_route),
}

/** Entry point only for immutable activity intents minted by the widget and tiles. */
class RouteShortcutActivity : ComponentActivity() {
    private data class Target(val kind: RouteShortcutKind, val guid: String, val version: String)

    private var waitingForConsent: Target? = null
    private var launchAllowed = true
    private val requestVpnConsent = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
        val target = waitingForConsent
        waitingForConsent = null
        if (target != null && ShortcutLaunchGate.acceptedConsent(
                result.resultCode == RESULT_OK,
                launchAllowed && LauncherManager.isConnectionRequestCurrent(target.version),
            )) launchTarget(target) else finish()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val kind = RouteShortcutKind.entries.firstOrNull { it.name == intent.getStringExtra(EXTRA_KIND) }
            ?: return finish()
        setContentView(TextView(this).apply {
            text = getString(kind.label)
            textSize = 18f
            gravity = android.view.Gravity.CENTER
        })

        if (savedInstanceState != null) {
            val guid = savedInstanceState.getString(STATE_GUID)
            val version = savedInstanceState.getString(STATE_VERSION)
            if (guid == null || version == null) finish() else waitingForConsent = Target(kind, guid, version)
            return
        }
        lifecycleScope.launch {
            if (SettingsManager.isRootMode()) return@launch unavailable(R.string.dicode_shortcut_root)
            val preSelection = LauncherManager.connectionRequestVersion()
            val guid = withContext(Dispatchers.IO) { resolve(kind) }
            if (!LauncherManager.isConnectionRequestCurrent(preSelection)) return@launch finish()
            if (guid == null) return@launch unavailable(kind.missingMessage())
            lifecycle.withResumed {
                if (!launchAllowed || !LauncherManager.isConnectionRequestCurrent(preSelection)) return@withResumed finish()
                val target = Target(kind, guid, LauncherManager.beginConnectionRequest())
                try {
                    val permission = ShortcutVpnConsent.prepare(this@RouteShortcutActivity)
                    if (permission == null) launchTarget(target)
                    else {
                        waitingForConsent = target
                        requestVpnConsent.launch(permission)
                    }
                } catch (_: RuntimeException) {
                    waitingForConsent = null
                    unavailable(R.string.dicode_shortcut_permission)
                }
            }
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        waitingForConsent?.let {
            outState.putString(STATE_GUID, it.guid)
            outState.putString(STATE_VERSION, it.version)
        }
        super.onSaveInstanceState(outState)
    }

    override fun onStop() {
        super.onStop()
        // OS consent is the one intentional exception. A user who backgrounds us
        // for anything else has not authorized a delayed background route start.
        if (waitingForConsent == null) {
            launchAllowed = false
            finish()
        }
    }

    private fun launchTarget(target: Target) = lifecycleScope.launch {
        val guid = withContext(Dispatchers.IO) { resolve(target.kind) }
            ?: return@launch unavailable(target.kind.missingMessage())
        if (guid != target.guid) return@launch unavailable(target.kind.missingMessage())
        if (!launchAllowed || !LauncherManager.isConnectionRequestCurrent(target.version)) return@launch finish()
        if (SettingsManager.isRootMode()) return@launch unavailable(R.string.dicode_shortcut_root)

        try {
            // Same Aether preparation and configured endpoint as MainActivity. Only the
            // explicitly chosen saved route is eligible; this does not add a scanner or account.
            if (MmkvManager.decodeServerConfig(guid)?.configType == EConfigType.AETHER &&
                MmkvManager.decodeSettingsBool(AppConfig.PREF_DICODE_AETHER_AUTO, false)) {
                withContext(Dispatchers.IO) { AetherTransportDiscovery.prepare(this@RouteShortcutActivity, guid) {} }
            }

            val stillEligible = withContext(Dispatchers.IO) { resolve(target.kind) == guid }
            if (!stillEligible || !LauncherManager.isConnectionRequestCurrent(target.version)) return@launch finish()
            lifecycle.withResumed {
                if (SettingsManager.isRootMode()) return@withResumed unavailable(R.string.dicode_shortcut_root)
                if (!launchAllowed || !LauncherManager.isConnectionRequestCurrent(target.version)) return@withResumed finish()
                if (!canDispatch(target)) return@withResumed unavailable(R.string.dicode_shortcut_permission)
                MmkvManager.setSelectServer(guid)
                // Use the daemon's normal serialized restart. If its ordered receiver
                // did not handle the request, start through the normal foreground launcher.
                MessageHelper.sendMsg2ServiceForResult(this@RouteShortcutActivity, AppConfig.MSG_STATE_RESTART, target.version) { handled ->
                    if (!handled) {
                        runCatching { canDispatch(target) }.onSuccess { allowed ->
                            if (allowed) LauncherManager.startService(this@RouteShortcutActivity, guid, target.version)
                        }.onFailure { unavailable(R.string.dicode_shortcut_permission) }
                    }
                    finish()
                }
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (_: Exception) {
            unavailable(R.string.dicode_shortcut_failed)
        }
    }

    private fun canDispatch(target: Target): Boolean = ShortcutLaunchGate.canDispatch(
        foreground = launchAllowed && lifecycle.currentState.isAtLeast(Lifecycle.State.RESUMED),
        current = LauncherManager.isConnectionRequestCurrent(target.version),
        rootMode = SettingsManager.isRootMode(),
        needsConsent = { ShortcutVpnConsent.prepare(this) != null },
    )

    private fun resolve(kind: RouteShortcutKind): String? =
        runCatching { RouteShortcutStore.resolve(this, kind) }.getOrNull()

    private fun RouteShortcutKind.missingMessage() =
        if (this == RouteShortcutKind.Fox) R.string.dicode_shortcut_no_fox
        else R.string.dicode_shortcut_no_last

    private fun unavailable(message: Int) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show()
        finish()
    }

    companion object {
        private const val EXTRA_KIND = "route_shortcut_kind"
        private const val STATE_GUID = "route_shortcut_guid"
        private const val STATE_VERSION = "route_shortcut_version"

        internal fun intent(context: Context, kind: RouteShortcutKind): Intent =
            Intent(context, RouteShortcutActivity::class.java).putExtra(EXTRA_KIND, kind.name)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

        internal fun pendingIntent(context: Context, kind: RouteShortcutKind): PendingIntent =
            PendingIntent.getActivity(context, kind.requestCode, intent(context, kind),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
    }
}

/** Shared with MainActivity so every foreground entry point follows Android VPN consent. */
internal object ShortcutVpnConsent {
    fun prepare(context: Context): Intent? = if (SettingsManager.isVpnMode()) VpnService.prepare(context) else null
}

internal enum class FoxToggleOutcome { STARTED, STOPPED, NO_FOX_ROUTE, NEEDS_VPN_CONSENT }

/** Background toggle helper shared by the Fox Quick Settings tile and Fox home widget. */
internal object FoxShortcutToggle {
    fun isFoxRouteRunning(context: Context): Boolean {
        if (!CoreServiceManager.isServiceRunning()) return false
        val runningName = CoreServiceManager.getRunningServerName()
        val selectedGuid = MmkvManager.getSelectServer()
        if (!selectedGuid.isNullOrEmpty()) {
            val selectedConfig = MmkvManager.decodeServerConfig(selectedGuid)
            val isSelectedFox = runCatching {
                FoxAccounts.resolveProfile(context, selectedConfig) != null
            }.getOrDefault(false)
            if (isSelectedFox && (runningName.isEmpty() || runningName == selectedConfig?.remarks.orEmpty())) {
                return true
            }
        }
        return runningName.contains("Firefox VPN") || runningName.contains(context.getString(R.string.fox_title))
    }

    fun toggle(context: Context, onNeedVpnConsent: () -> Unit): FoxToggleOutcome {
        if (isFoxRouteRunning(context)) {
            LauncherManager.stopService(context)
            return FoxToggleOutcome.STOPPED
        }
        val guid = runCatching { RouteShortcutStore.resolve(context, RouteShortcutKind.Fox) }.getOrNull()
        if (guid == null) {
            Toast.makeText(context, R.string.dicode_shortcut_no_fox, Toast.LENGTH_LONG).show()
            return FoxToggleOutcome.NO_FOX_ROUTE
        }
        val needsConsent = runCatching { ShortcutVpnConsent.prepare(context) != null }.getOrDefault(true)
        if (needsConsent) {
            onNeedVpnConsent()
            return FoxToggleOutcome.NEEDS_VPN_CONSENT
        }
        MmkvManager.setSelectServer(guid)
        if (CoreServiceManager.isServiceRunning()) {
            LauncherManager.restartServiceOrStart(context) {
                LauncherManager.startServiceFromToggle(context)
            }
        } else {
            LauncherManager.startServiceFromToggle(context)
        }
        return FoxToggleOutcome.STARTED
    }
}
