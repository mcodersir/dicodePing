package com.v2ray.ang.core

import java.util.concurrent.CancellationException

/** No execution, traffic, configuration output, settings writes, or automatically applied fixes. */
internal class AndroidConnectionTroubleshooter514(
    private val eligible: () -> Boolean,
    private val inspectSelectedRoute: () -> Finding,
) {
    enum class Finding {
        Unavailable, NoSelection, UnreadableSelection, UnsupportedMode, Imported, Complex, OtherCore,
        UnverifiedGraph, StorageUnavailable, ChangedDuringReview, LocallyQualified,
    }

    /** Called only by the explicit button, from the caller's IO dispatcher. */
    fun inspect(): Finding = try {
        if (eligible()) inspectSelectedRoute() else Finding.Unavailable
    } catch (cancelled: CancellationException) {
        throw cancelled
    } catch (_: RuntimeException) {
        Finding.Unavailable
    }
}
