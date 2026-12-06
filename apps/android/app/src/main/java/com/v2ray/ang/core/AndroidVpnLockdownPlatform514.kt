package com.v2ray.ang.core

import android.app.Activity
import android.content.ActivityNotFoundException
import android.content.Intent
import android.os.Build
import android.os.ParcelFileDescriptor
import android.provider.Settings
import androidx.annotation.RequiresApi
import com.v2ray.ang.core.AndroidVpnLockdownEvidence514.Flags
import com.v2ray.ang.core.AndroidVpnLockdownEvidence514.Status
import com.v2ray.ang.service.CoreVpnService

/** Platform bridge: reads only Android's public VpnService flags, never device settings or traffic. */
internal object AndroidVpnLockdownPlatform514 {
    /**
     * Call off the UI thread after capturing the daemon's ready owner and current generation.
     * The fence must not accept a replacement/restart; a TUN receipt alone does not prove readiness.
     */
    fun observe(
        vpn: CoreVpnService?,
        interfaceFd: ParcelFileDescriptor?,
        stillOwnsExactReadyGeneration: (CoreVpnService) -> Boolean,
    ): Status {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return Status.UnsupportedApi
        val owner = vpn ?: return Status.NoReadyOwner
        val fd = interfaceFd ?: return Status.NoReadyOwner
        val receipt = owner.appliedSplitTunnelFor(fd) ?: return Status.NoReadyOwner
        return AndroidVpnLockdownEvidence514.observe(
            sdk = Build.VERSION.SDK_INT,
            ownsExactReadyGeneration = {
                owner.appliedSplitTunnelFor(fd) === receipt && stillOwnsExactReadyGeneration(owner) &&
                    owner.appliedSplitTunnelFor(fd) === receipt
            },
            readFlags = { readOwnFlags(owner) },
        )
    }

    @RequiresApi(Build.VERSION_CODES.Q)
    private fun readOwnFlags(owner: CoreVpnService): Flags =
        Flags(alwaysOn = owner.isAlwaysOn, lockdown = owner.isLockdownEnabled)

    /** Build the system enrollment handoff; no package, extra, or proposed settings mutation. */
    fun settingsIntent(): Intent = Intent(Settings.ACTION_VPN_SETTINGS)

    enum class Handoff { OpenedSystemSettings, SettingsUnavailable }

    /** Call only from the user's explicit Open system VPN settings action. */
    fun openSettingsFromUserAction(activity: Activity): Handoff = try {
        activity.startActivity(settingsIntent())
        Handoff.OpenedSystemSettings
    } catch (_: ActivityNotFoundException) {
        Handoff.SettingsUnavailable
    } catch (_: SecurityException) {
        Handoff.SettingsUnavailable
    }
}
