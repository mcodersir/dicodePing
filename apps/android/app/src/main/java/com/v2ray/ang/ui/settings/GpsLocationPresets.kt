package com.v2ray.ang.ui.settings

import java.text.Normalizer
import java.util.Locale

/** Approximate city centres for reproducible tests, not device or account locations. */
internal object GpsLocationPresets {
    data class Preset(val en: String, val fa: String, val latitude: String, val longitude: String, val aliases: String = "") {
        fun label(persian: Boolean) = if (persian) fa else en
    }

    private val catalog = listOf(
        Preset("Tehran", "تهران", "35.6892", "51.3890", "Iran ایران"),
        Preset("Mashhad", "مشهد", "36.2605", "59.6168", "Iran ایران"),
        Preset("Shiraz", "شیراز", "29.5918", "52.5837", "Iran ایران"),
        Preset("Isfahan", "اصفهان", "32.6546", "51.6680", "Esfahan Iran ایران"),
        Preset("Tabriz", "تبریز", "38.0800", "46.2919", "Iran ایران"),
        Preset("Bandar Abbas", "بندرعباس", "27.1832", "56.2666", "Iran ایران"),
        Preset("Istanbul", "استانبول", "41.0082", "28.9784", "Türkiye Turkey ترکیه"),
        Preset("Dubai", "دبی", "25.2048", "55.2708", "UAE امارات"),
        Preset("Berlin", "برلین", "52.5200", "13.4050", "Germany Deutschland آلمان"),
        Preset("London", "لندن", "51.5074", "-0.1278", "UK United Kingdom بریتانیا"),
        Preset("Toronto", "تورنتو", "43.6532", "-79.3832", "Canada کانادا"),
        Preset("New York", "نیویورک", "40.7128", "-74.0060", "NYC United States آمریکا"),
        Preset("Tokyo", "توکیو", "35.6762", "139.6503", "Japan ژاپن"),
        Preset("Sydney", "سیدنی", "-33.8688", "151.2093", "Australia استرالیا"),
    )

    fun search(query: String): List<Preset> {
        val key = normalize(query)
        if (key.isEmpty()) return catalog.toList()
        return catalog.filter { preset ->
            normalize(preset.en).contains(key) || normalize(preset.fa).contains(key) ||
                normalize(preset.aliases).contains(key)
        }
    }

    private fun normalize(text: String): String = Normalizer.normalize(text.lowercase(Locale.ROOT), Normalizer.Form.NFKD)
        .replace('ي', 'ی').replace('ى', 'ی').replace('ك', 'ک')
        .filter { it.isLetterOrDigit() }
}
