package com.v2ray.ang

import android.app.Application
import android.content.Context
import androidx.core.content.ContextCompat
import androidx.work.Configuration
import androidx.work.WorkManager
import com.v2ray.ang.AppConfig.ANG_PACKAGE
import com.v2ray.ang.core.AetherCoreManager
import com.v2ray.ang.handler.AppLocaleManager
import com.v2ray.ang.handler.MmkvManager
import com.v2ray.ang.handler.SettingsManager
import com.v2ray.ang.dto.entities.SubscriptionItem
import com.v2ray.ang.ui.compose.ThemeManager

class AngApplication : Application() {
    companion object {
        lateinit var application: AngApplication
    }

    /**
     * Attaches the base context to the application.
     * @param base The base context.
     */
    override fun attachBaseContext(base: Context?) {
        super.attachBaseContext(base?.let(ContextCompat::getContextForLanguage))
        application = this
    }

    private val workManagerConfiguration: Configuration = Configuration.Builder()
        .setDefaultProcessName("${ANG_PACKAGE}:bg")
        .build()

    /**
     * Initializes the application.
     */
    override fun onCreate() {
        super.onCreate()
        com.v2ray.ang.util.DiagnosticArchive.initialize(this)

        MmkvManager.initialize(this)
        // Provision once. A user who later removes this feed keeps that choice.
        if (!MmkvManager.decodeSettingsBool("dicode-serverless-provisioned-4998", false)) {
            if (MmkvManager.decodeSubscriptions().none { it.subscription.url.substringBefore('#') == AppConfig.DICODE_SERVERLESS_SUBSCRIPTION_URL.substringBefore('#') }) {
                MmkvManager.encodeSubscription("__dicode_serverless__", SubscriptionItem(
                    remarks = "DicodeNV", url = AppConfig.DICODE_SERVERLESS_SUBSCRIPTION_URL,
                    enabled = true, autoUpdate = true, updateInterval = 60))
            }
            MmkvManager.encodeSettings("dicode-serverless-provisioned-4998", true)
        }

        MmkvManager.decodeSubscriptions().filter {
            it.subscription.url.substringBefore('#') == AppConfig.DICODE_SERVERLESS_SUBSCRIPTION_URL.substringBefore('#')
        }.forEach {
            if (it.subscription.remarks != "DicodeNV") {
                it.subscription.remarks = "DicodeNV"
                MmkvManager.encodeSubscription(it.guid, it.subscription)
            }
        }

        // Retire the built-in aggregation subscription on both fresh installs and upgrades.
        MmkvManager.decodeSubscriptions().filter {
            it.guid == AppConfig.DICODE_SPO_SUBSCRIPTION_ID ||
                it.subscription.url == AppConfig.DICODE_SPO_SUBSCRIPTION_URL ||
                it.subscription.remarks.startsWith("DicodeSpo", ignoreCase = true)
        }.forEach { MmkvManager.removeSubscription(it.guid) }

        if (com.v2ray.ang.handler.PrimarySubscriptionSources.shouldProvisionPrimary(
                MmkvManager.decodeSubscription(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID) != null,
                MmkvManager.decodeSettingsBool("dicode-primary-deleted", false),
                !MmkvManager.decodeSettingsString(AppConfig.PREF_MODE).isNullOrEmpty())) {
            MmkvManager.encodeSubscription(
                AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID,
                SubscriptionItem(
                    remarks = "Dicode Config Checker",
                    url = AppConfig.DICODE_PRIMARY_SUBSCRIPTION_URL,
                    enabled = true,
                    autoUpdate = true,
                    updateInterval = 60,
                ),
            )
        }

        val primary = MmkvManager.decodeSubscription(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID)
        if (primary != null) {
            primary.remarks = "Dicode Config Checker"
            primary.url = AppConfig.DICODE_PRIMARY_SUBSCRIPTION_URL
            MmkvManager.encodeSubscription(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, primary)
        }
        // One-time split. A deleted supplemental feed stays deleted after future launches.
        if (!MmkvManager.decodeSettingsBool("dicode-subscriptions-split-497", false)) {
            if (primary != null) {
                val existing = MmkvManager.decodeSubscriptions().firstOrNull { it.subscription.url == AppConfig.DICODE_SECONDARY_SUBSCRIPTION_URL }
                val secondaryId = existing?.guid ?: MmkvManager.encodeSubscription(
                    AppConfig.DICODE_SECONDARY_SUBSCRIPTION_ID,
                    SubscriptionItem(remarks = "Community Configs", url = AppConfig.DICODE_SECONDARY_SUBSCRIPTION_URL,
                        enabled = true, autoUpdate = true, updateInterval = 60))
                existing?.let { it.subscription.remarks = "Community Configs"; MmkvManager.encodeSubscription(it.guid, it.subscription) }
                // Old primary rows had no source provenance. Preserve them and their diagnostics
                // in the removable group until its next refresh, instead of discarding working routes.
                MmkvManager.moveSubscriptionProfiles(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID, secondaryId)
            }
            MmkvManager.encodeSettings("dicode-subscriptions-split-497", true)
        }
        val subscriptionOrder = MmkvManager.decodeSubsList()
        subscriptionOrder.remove(AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID)
        if (primary != null) subscriptionOrder.add(0, AppConfig.DICODE_PRIMARY_SUBSCRIPTION_ID)
        val community = MmkvManager.decodeSubscriptions().firstOrNull {
            it.guid == AppConfig.DICODE_SECONDARY_SUBSCRIPTION_ID ||
                it.subscription.url == AppConfig.DICODE_SECONDARY_SUBSCRIPTION_URL
        }
        if (community != null) {
            if (community.subscription.remarks != "Community Configs") {
                community.subscription.remarks = "Community Configs"
                MmkvManager.encodeSubscription(community.guid, community.subscription)
            }
            subscriptionOrder.remove(community.guid)
            subscriptionOrder.add(0, community.guid)
        }
        MmkvManager.encodeSubsList(subscriptionOrder)

        AppLocaleManager.initialize(this)

        // Initialize WorkManager with the custom configuration
        WorkManager.initialize(this, workManagerConfiguration)

        // Ensure critical preference defaults are present in MMKV early
        SettingsManager.initApp(this)
        if (!MmkvManager.decodeSettingsBool("dicode-auto-test-disabled-5195", false)) {
            MmkvManager.encodeSettings(AppConfig.PREF_DICODE_AUTO_TEST, false)
            MmkvManager.encodeSettings("dicode-auto-test-disabled-5195", true)
        }

        // PattNG: the Aether cores of this process listen on the port of the settings.
        AetherCoreManager.listenPortSource = SettingsManager::getAetherListenPort

        // Initialize theme state from MMKV
        ThemeManager.refresh()

        val currentProc = if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.P) {
            Application.getProcessName()
        } else {
            packageName
        }
        if (!currentProc.endsWith(":bg")) {
            com.v2ray.ang.ui.settings.MockGpsController.restoreFromPreferences(this)
        }
    }
}
