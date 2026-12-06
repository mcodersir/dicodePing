#!/usr/bin/env python3
"""Exercise the actual production tile class against strict Android API contract doubles."""

import argparse
import os
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PACKAGE = Path("apps/android/app/src/main/java/com/v2ray/ang")
TILE = PACKAGE / "service/RouteShortcutTileService.kt"
ACTIVITY = PACKAGE / "ui/shortcuts/RouteShortcutActivity.kt"

STUBS = {
    "SuppressLint.kt": """package android.annotation
@Target(AnnotationTarget.FUNCTION)
annotation class SuppressLint(vararg val value: String)
""",
    "Context.kt": """package android.content
open class Context {
    fun getString(id: Int) = id.toString()
}
class Intent(val context: Context, val component: Class<*>) {
    var flags = 0
    val extras = linkedMapOf<String, String>()
    fun putExtra(key: String, value: String): Intent = apply { extras[key] = value }
    fun addFlags(value: Int): Intent = apply { flags = flags or value }
    companion object { const val FLAG_ACTIVITY_NEW_TASK = 0x10000000 }
}
""",
    "PendingIntent.kt": """package android.app
import android.content.Context
import android.content.Intent
class PendingIntent(val context: Context, val requestCode: Int, val intent: Intent, val flags: Int) {
    companion object {
        const val FLAG_IMMUTABLE = 0x04000000
        const val FLAG_UPDATE_CURRENT = 0x08000000
        var creations = 0
        fun getActivity(context: Context, requestCode: Int, intent: Intent, flags: Int): PendingIntent {
            creations++
            return PendingIntent(context, requestCode, intent, flags)
        }
    }
}
""",
    "Build.kt": """package android.os
object Build {
    object VERSION { @JvmField var SDK_INT = 0 }
    object VERSION_CODES { const val UPSIDE_DOWN_CAKE = 34 }
}
""",
    "Icon.kt": """package android.graphics.drawable
import android.content.Context
class Icon(val context: Context, val id: Int) {
    companion object { fun createWithResource(context: Context, id: Int) = Icon(context, id) }
}
""",
    "TileService.kt": """package android.service.quicksettings
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.graphics.drawable.Icon
import android.os.Build
class Tile {
    var state = -1
    var label = ""
    var icon: Icon? = null
    var updates = 0
    fun updateTile() { updates++ }
    companion object { const val STATE_INACTIVE = 1 }
}
open class TileService : Context() {
    val qsTile: Tile? = Tile()
    var isLocked = false
    var unlock: Runnable? = null
    var legacy: Intent? = null
    var modern: PendingIntent? = null
    open fun attachBaseContext(newBase: Context?) {}
    open fun onStartListening() {}
    open fun onClick() {}
    fun unlockAndRun(action: Runnable) {
        check(unlock == null)
        unlock = action
    }
    fun startActivityAndCollapse(intent: Intent) {
        check(Build.VERSION.SDK_INT < 34) { "legacy overload reached Android 14+" }
        check(legacy == null && modern == null)
        legacy = intent
    }
    fun startActivityAndCollapse(intent: PendingIntent) {
        check(Build.VERSION.SDK_INT >= 34) { "API 34 overload reached older Android" }
        check(legacy == null && modern == null)
        modern = intent
    }
}
""",
    "AppLocaleManager.kt": """package com.v2ray.ang.handler
import android.content.Context
object AppLocaleManager { fun localizedContext(context: Context): Context = context }
""",
    "R.kt": """package com.v2ray.ang
object R {
    object string {
        const val dicode_shortcut_fox = 101
        const val dicode_shortcut_last_successful = 102
    }
    object drawable {
        const val ic_shortcut_fox = 201
        const val ic_shortcut_last_route = 202
    }
}
""",
    "Runner.kt": """package contract
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import com.v2ray.ang.service.FoxQuickSettingsTileService
import com.v2ray.ang.service.LastRouteQuickSettingsTileService
import com.v2ray.ang.ui.shortcuts.RouteShortcutActivity

fun main() {
    for (api in listOf(28, 33, 34, 37)) for (locked in listOf(false, true)) {
        Build.VERSION.SDK_INT = api
        for ((target, service) in listOf(
            "Fox" to FoxQuickSettingsTileService(),
            "LastSuccessful" to LastRouteQuickSettingsTileService(),
        )) {
            val (code, label, icon) = if (target == "Fox") Triple(7101, 101, 201) else Triple(7102, 102, 202)
            PendingIntent.creations = 0
            service.onStartListening()
            val tile = checkNotNull(service.qsTile)
            check(tile.state == Tile.STATE_INACTIVE)
            check(tile.label == label.toString())
            check(tile.icon?.id == icon && tile.updates == 1)
            service.isLocked = locked
            service.onClick()
            if (locked) {
                check(service.legacy == null && service.modern == null && PendingIntent.creations == 0)
                checkNotNull(service.unlock).run()
            } else {
                check(service.unlock == null)
            }
            val payload = if (api < 34) {
                check(service.modern == null && PendingIntent.creations == 0)
                checkNotNull(service.legacy)
            } else {
                check(service.legacy == null && PendingIntent.creations == 1)
                val token = checkNotNull(service.modern)
                check(token.context === service && token.requestCode == code)
                check(token.flags == (PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
                token.intent
            }
            check(payload.context === service && payload.component == RouteShortcutActivity::class.java)
            check(payload.flags == Intent.FLAG_ACTIVITY_NEW_TASK)
            check(payload.extras == mapOf("route_shortcut_kind" to target))
            println("PASS API=$api target=$target locked=$locked")
        }
    }
}
""",
}


def factories(source: str) -> str:
    # Transplant only the exact production enum and companion. The rest of the activity owns
    # VPN consent, UI, and runtime state and is deliberately never executed by this fixture.
    enum_start = source.index("internal enum class RouteShortcutKind(")
    enum_end = source.index("\n}", enum_start) + len("\n}")
    companion_start = source.index("    companion object {")
    companion_end = source.index("\n    }\n}", companion_start) + len("\n    }")
    return (
        "package com.v2ray.ang.ui.shortcuts\n"
        "import android.app.PendingIntent\n"
        "import android.content.Context\n"
        "import android.content.Intent\n"
        "import com.v2ray.ang.R\n\n"
        + source[enum_start:enum_end]
        + "\n\nclass RouteShortcutActivity {\n"
        + source[companion_start:companion_end]
        + "\n}\n"
    )


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--compiler-classpath", required=True, help="Local Kotlin K2 JVM compiler and its runtime classpath")
    parser.add_argument("--stdlib", required=True, type=Path, help="Local Kotlin standard library JAR")
    parser.add_argument("--java", default="java")
    args = parser.parse_args()
    with TemporaryDirectory() as tmp:
        directory = Path(tmp)
        for name, source in STUBS.items():
            (directory / name).write_text(source, encoding="utf-8")
        (directory / "RouteShortcutActivity.kt").write_text(
            factories((ROOT / ACTIVITY).read_text(encoding="utf-8")), encoding="utf-8",
        )
        output = directory / "fixture.jar"
        subprocess.run(
            [args.java, "-cp", args.compiler_classpath, "org.jetbrains.kotlin.cli.jvm.K2JVMCompiler",
             "-Werror", "-no-stdlib", "-no-reflect", "-classpath", str(args.stdlib),
             "-d", str(output), str(ROOT / TILE), *map(str, sorted(directory.glob("*.kt")))],
            check=True,
        )
        subprocess.run(
            [args.java, "-cp", os.pathsep.join(map(str, (output, args.stdlib))), "contract.RunnerKt"],
            check=True,
        )


if __name__ == "__main__":
    main()
