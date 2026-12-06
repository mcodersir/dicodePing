package com.v2ray.ang.receiver

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.widget.RemoteViews
import com.v2ray.ang.R
import com.v2ray.ang.ui.shortcuts.RouteShortcutActivity
import com.v2ray.ang.ui.shortcuts.RouteShortcutKind

/** Widget updates only render UI. An explicit tap is the only route entry point. */
class FoxRouteWidgetProvider : AppWidgetProvider() {
    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        val widget = RemoteViews(context.packageName, R.layout.widget_fox_route)
        widget.setOnClickPendingIntent(R.id.fox_route_widget_button,
            RouteShortcutActivity.pendingIntent(context, RouteShortcutKind.Fox))
        ids.forEach { manager.updateAppWidget(it, widget) }
    }
}
