package com.v2ray.ang.ui.settings

import android.webkit.GeolocationPermissions
import android.webkit.WebChromeClient
import android.webkit.WebView
import com.v2ray.ang.handler.MmkvManager

/**
 * Injects navigator.geolocation and permissions overrides into app-owned WebViews
 * whenever persistent GPS spoofing is active.
 */
internal object MockGpsWebViewHook {
    fun buildGeolocationOverrideScript(point: MockGpsPoint): String {
        val lat = point.latitude
        val lon = point.longitude
        return """
            (function() {
                if (typeof navigator === 'undefined') return;
                var spoofedCoords = {
                    latitude: $lat,
                    longitude: $lon,
                    altitude: null,
                    accuracy: 10,
                    altitudeAccuracy: null,
                    heading: null,
                    speed: null
                };
                function makePos() {
                    return { coords: Object.assign({}, spoofedCoords), timestamp: Date.now() };
                }
                var watchSeq = 1;
                var timers = {};
                var geoOverride = {
                    getCurrentPosition: function(success, error, options) {
                        if (typeof success === 'function') {
                            setTimeout(function() { success(makePos()); }, 0);
                        }
                    },
                    watchPosition: function(success, error, options) {
                        var id = watchSeq++;
                        if (typeof success === 'function') {
                            setTimeout(function() { success(makePos()); }, 0);
                            timers[id] = setInterval(function() { success(makePos()); }, 5000);
                        }
                        return id;
                    },
                    clearWatch: function(id) {
                        if (timers[id]) {
                            clearInterval(timers[id]);
                            delete timers[id];
                        }
                    }
                };
                try {
                    Object.defineProperty(navigator, 'geolocation', {
                        configurable: true,
                        get: function() { return geoOverride; }
                    });
                } catch (_) {
                    navigator.geolocation = geoOverride;
                }
                if (navigator.permissions && typeof navigator.permissions.query === 'function') {
                    var origQuery = navigator.permissions.query.bind(navigator.permissions);
                    navigator.permissions.query = function(desc) {
                        if (desc && desc.name === 'geolocation') {
                            return Promise.resolve({
                                state: 'granted',
                                name: 'geolocation',
                                onchange: null,
                                addEventListener: function() {},
                                removeEventListener: function() {},
                                dispatchEvent: function() { return true; }
                            });
                        }
                        return origQuery(desc);
                    };
                }
            })();
        """.trimIndent()
    }

    internal fun activePoint(): MockGpsPoint? {
        MockGpsController.currentPoint()?.let { return it }
        val enabled = runCatching { MmkvManager.decodeSettingsBool(MockGpsController.PREF_ENABLED, false) }.getOrDefault(false)
        if (!enabled) return null
        val lat = runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_LAT) }.getOrNull().orEmpty()
        val lon = runCatching { MmkvManager.decodeSettingsString(MockGpsController.PREF_LON) }.getOrNull().orEmpty()
        return MockGpsPoint.parse(lat, lon)
    }

    @Suppress("DEPRECATION")
    fun configure(webView: WebView) {
        webView.settings.setGeolocationEnabled(true)
        webView.webChromeClient = object : WebChromeClient() {
            override fun onGeolocationPermissionsShowPrompt(
                origin: String?,
                callback: GeolocationPermissions.Callback?,
            ) {
                val active = activePoint() != null
                callback?.invoke(origin, active, false)
            }
        }
    }

    fun injectIfActive(webView: WebView?) {
        val view = webView ?: return
        val point = activePoint() ?: return
        view.evaluateJavascript(buildGeolocationOverrideScript(point), null)
    }
}
