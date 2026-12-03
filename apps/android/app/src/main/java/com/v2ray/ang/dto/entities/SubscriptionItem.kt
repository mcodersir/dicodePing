package com.v2ray.ang.dto.entities

data class SubscriptionItem(
    var remarks: String = "",
    var url: String = "",
    var enabled: Boolean = true,
    val addedTime: Long = System.currentTimeMillis(),
    var lastUpdated: Long = -1,
    var autoUpdate: Boolean = false,
    var updateInterval: Long = 1440, // in minutes, default to 24 hours
    var prevProfile: String? = null,
    var nextProfile: String? = null,
    var filter: String? = null,
    var allowInsecureUrl: Boolean = false,
    var userAgent: String? = null,
    var requestHeaders: String? = null,
    var uploadBytes: Long = 0,
    var downloadBytes: Long = 0,
    var totalBytes: Long = 0,
    var expireUnix: Long = 0,
    var overrideAddress: String? = null,
    var overridePort: Int? = null,
    var hiddenFromTabs: Boolean = false,
)

