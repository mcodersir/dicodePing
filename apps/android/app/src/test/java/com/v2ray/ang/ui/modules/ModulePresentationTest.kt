package com.v2ray.ang.ui.modules

import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test

class ModulePresentationTest {
    @Test fun persianArabicFormsDigitsAndWhitespaceSearchTheSameCatalog() {
        assertTrue(moduleMatches("مسدود كردن تبلیغات", "مسدودکردن دامنه‌های تبلیغات", "مسدود کردن تبلیغات"))
        assertTrue(moduleMatches("  مسدود   ۴۴۳ ", "مسدودکردن UDP 443"))
        assertTrue(moduleMatches("ردیاب ها", "ردياب‌ها"))
        assertTrue(moduleMatches("udp", "UDP 443"))
        assertFalse(moduleMatches("بازی", "فیلترهای ترافیک"))
    }

    @Test fun selectedPreferencesNeverBecomeEvidenceOfAppliedRuntime() {
        assertEquals(ModuleRouteNote.ImportReadOnly, routeNote(ModuleProfileContext.Imported, rootSelected = true))
        assertEquals(ModuleRouteNote.Unverified, routeNote(ModuleProfileContext.Unknown, rootSelected = false))
        assertEquals(ModuleRouteNote.SelectProfile, routeNote(ModuleProfileContext.None, rootSelected = false))
        assertEquals(ModuleRouteNote.ChainNeedsVerification, routeNote(ModuleProfileContext.Chain, rootSelected = false))
        assertEquals(ModuleRouteNote.ManagedNeedsVerification, routeNote(ModuleProfileContext.AppManaged, rootSelected = false))
        assertEquals(ModuleRouteNote.RootLegacy, routeNote(ModuleProfileContext.AppManaged, rootSelected = true))
    }
}
