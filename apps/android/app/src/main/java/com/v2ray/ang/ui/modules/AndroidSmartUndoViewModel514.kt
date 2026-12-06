package com.v2ray.ang.ui.modules

import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.ViewModel
import com.v2ray.ang.core.AndroidSmartRoutePolicy
import com.v2ray.ang.core.AndroidSmartRuntime514

/** Retain the single private Undo receipt across rotation only, never in an Activity state bundle. */
internal class AndroidSmartUndoViewModel514 : ViewModel() {
    private var receipt by mutableStateOf<AndroidSmartRoutePolicy.Saved?>(null)

    fun retain(saved: AndroidSmartRoutePolicy.Saved) {
        receipt = saved
    }

    fun clear() {
        receipt = null
    }

    fun availableFor(state: AndroidSmartRuntime514.State?): AndroidSmartRoutePolicy.Saved? {
        val ready = state as? AndroidSmartRuntime514.State.Ready ?: return null
        return receipt?.takeIf { AndroidSmartRoutePolicy.canOfferUndo(it, ready.binding, ready.version) }
    }

    fun reconcile(state: AndroidSmartRuntime514.State) {
        if (state is AndroidSmartRuntime514.State.Ready && availableFor(state) == null) clear()
    }
}
