package com.v2ray.ang.ui.shortcuts

import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Assertions.assertNull
import org.junit.jupiter.api.Test

class ShortcutRouteChoiceTest {
    @Test
    fun onlyExistingEligibleCandidatesCanBePicked() {
        assertEquals("valid", ShortcutRouteChoice.fox("deleted", "pending", listOf("valid")))
        assertNull(ShortcutRouteChoice.fox("deleted", "pending", emptyList()))
        assertNull(ShortcutRouteChoice.fox("deleted", "", listOf("", "one", "two")))
    }

    @Test
    fun lastSuccessfulFoxTakesPrecedenceOverSelectedFox() {
        assertEquals("used", ShortcutRouteChoice.fox("used", "selected", listOf("selected", "used")))
        assertEquals("selected", ShortcutRouteChoice.fox(null, "selected", listOf("selected", "other")))
    }

    @Test
    fun lastRouteDoesNotFallBackToAnUnrelatedRoute() {
        assertEquals("last", ShortcutRouteChoice.lastSuccessful("last") { it == "last" })
        assertNull(ShortcutRouteChoice.lastSuccessful("deleted") { it == "different" })
        assertNull(ShortcutRouteChoice.lastSuccessful(null) { error("Do not read a route without history") })
    }
}
