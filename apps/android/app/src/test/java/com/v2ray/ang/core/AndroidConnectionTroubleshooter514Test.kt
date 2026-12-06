package com.v2ray.ang.core

import com.google.gson.JsonParser
import com.v2ray.ang.core.AndroidConnectionTroubleshooter514.Finding
import org.junit.jupiter.api.Assertions.*
import org.junit.jupiter.api.Test
import java.util.concurrent.CancellationException

class AndroidConnectionTroubleshooter514Test {
    @Test fun noSourceReadUntilAdmittedExplicitAction() {
        var admitted = false
        var reads = 0
        val checker = AndroidConnectionTroubleshooter514({ admitted }) {
            reads++
            Finding.NoSelection
        }
        assertEquals(0, reads)
        assertEquals(Finding.Unavailable, checker.inspect())
        assertEquals(0, reads)
        admitted = true
        assertEquals(Finding.NoSelection, checker.inspect())
        assertEquals(1, reads)
    }

    @Test fun boundedFindingsDoNotLeakExceptionsAndCancellationIsNotConverted() {
        for (finding in Finding.entries) {
            assertEquals(finding, AndroidConnectionTroubleshooter514({ true }) { finding }.inspect())
        }
        val error = AndroidConnectionTroubleshooter514({ true }) { error("private fixture") }
        assertEquals(Finding.Unavailable, error.inspect())
        val cancelled = AndroidConnectionTroubleshooter514({ true }) { throw CancellationException() }
        assertThrows(CancellationException::class.java) { cancelled.inspect() }
    }

    @Test fun exactReadOnlyCatalogRoleDoesNotAuthorizeUnknownPermissionOrReconnect() {
        val root = JsonParser.parseString(ModuleCatalogData514.Json).asJsonObject
        val row = root.getAsJsonArray("modules").first {
            it.asJsonObject.get("id").asString == "troubleshooter"
        }.asJsonObject
        row.addProperty("activation", "explicit_action")
        row.addProperty("effect", "local_lab")
        row.add("support", JsonParser.parseString(
            """[{"platform":["android"],"mode":["local_lab"],"ownership":null,"core":null,"capabilities":["android_offline_route_preflight"],"result":"code_backed"}]"""
        ))
        fun eligible() = AndroidModuleCatalogPolicy514.fromJson(root.toString()).supportsTroubleshootPreflight()
        assertTrue(eligible())
        row.addProperty("reconnect", "next_connection")
        assertFalse(eligible())
        row.addProperty("reconnect", "none")
        row.add("permissions", JsonParser.parseString("""["network"]"""))
        assertFalse(eligible())
    }
}
