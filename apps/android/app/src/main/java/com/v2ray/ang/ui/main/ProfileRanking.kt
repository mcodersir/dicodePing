package com.v2ray.ang.ui.main

internal enum class ProfileRanking { Default, LowestLatency, HighestSpeed }

internal fun Double?.validDownloadSpeed(): Double? =
    this?.takeIf { it.isFinite() && it >= 0.0 }

internal fun <T> rankProfiles(
    rows: List<T>,
    ranking: ProfileRanking,
    latencyMillis: (T) -> Long,
    downloadMbps: (T) -> Double?,
): List<T> = when (ranking) {
    ProfileRanking.Default -> rows
    ProfileRanking.LowestLatency -> rows.sortedWith(
        compareBy<T> { latencyMillis(it) <= 0L }.thenBy { latencyMillis(it).coerceAtLeast(0L) },
    )
    ProfileRanking.HighestSpeed -> rows.sortedByDescending { downloadMbps(it).validDownloadSpeed() ?: -1.0 }
}

internal data class ProfileQuota(val usedGigabytes: Double, val remainingGigabytes: Double, val fraction: Float)

internal fun profileQuota(total: Long, upload: Long, download: Long): ProfileQuota? {
    if (total <= 0L) return null
    val used = upload.coerceAtLeast(0L).toDouble() + download.coerceAtLeast(0L).toDouble()
    return ProfileQuota(
        usedGigabytes = used / 1e9,
        remainingGigabytes = (total.toDouble() - used).coerceAtLeast(0.0) / 1e9,
        fraction = (used / total).toFloat().coerceIn(0f, 1f),
    )
}
