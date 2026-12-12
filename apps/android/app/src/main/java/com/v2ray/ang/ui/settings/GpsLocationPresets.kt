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

    private val countryCoordinates = mapOf(
        "IR" to ("35.6892" to "51.3890"),
        "TR" to ("41.0082" to "28.9784"),
        "AE" to ("25.2048" to "55.2708"),
        "DE" to ("50.1109" to "8.6821"),
        "NL" to ("52.3676" to "4.9041"),
        "GB" to ("51.5074" to "-0.1278"),
        "FR" to ("48.8566" to "2.3522"),
        "US" to ("40.7128" to "-74.0060"),
        "CA" to ("43.6532" to "-79.3832"),
        "JP" to ("35.6762" to "139.6503"),
        "SG" to ("1.3521" to "103.8198"),
        "FI" to ("60.1699" to "24.9384"),
        "SE" to ("59.3293" to "18.0686"),
        "CH" to ("47.3769" to "8.5417"),
        "AT" to ("48.2082" to "16.3738"),
        "IT" to ("41.9028" to "12.4964"),
        "ES" to ("40.4168" to "-3.7038"),
        "PL" to ("52.2297" to "21.0122"),
        "AU" to ("-33.8688" to "151.2093"),
        "HK" to ("22.3193" to "114.1694"),
        "KR" to ("37.5665" to "126.9780"),
        "IN" to ("19.0760" to "72.8777"),
        "RU" to ("55.7558" to "37.6173"),
    )

    fun findByCountryCode(countryCode: String?): Pair<Double, Double>? {
        val code = countryCode?.trim()?.uppercase(Locale.ROOT) ?: return null
        val coords = countryCoordinates[code] ?: return null
        val lat = coords.first.toDoubleOrNull() ?: return null
        val lon = coords.second.toDoubleOrNull() ?: return null
        return lat to lon
    }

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
