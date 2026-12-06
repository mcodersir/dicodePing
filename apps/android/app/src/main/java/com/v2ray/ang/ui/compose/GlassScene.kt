package com.v2ray.ang.ui.compose

import androidx.annotation.StringRes
import com.v2ray.ang.R

enum class GlassScene(val key: String, @param:StringRes val title: Int) {
    Default("glass", R.string.dicode_glass_scene_default),
    Light("light", R.string.dicode_glass_scene_light),
    Aquatic("aquatic", R.string.dicode_glass_scene_aquatic),
    Desert("desert", R.string.dicode_glass_scene_desert),
    Dusk("dusk", R.string.dicode_glass_scene_dusk),
    NightSky("night-sky", R.string.dicode_glass_scene_night_sky);

    companion object {
        fun fromStored(value: String?): GlassScene = entries.firstOrNull { it.key == value } ?: Default
    }
}
