package com.v2ray.ang.core

import com.v2ray.ang.core.ModuleJsonStructure514.Core
import com.v2ray.ang.core.ModuleJsonStructure514.Reason
import org.junit.jupiter.api.Assertions.assertEquals
import org.junit.jupiter.api.Test

class ModuleJsonStructure514Test {
    private val xray = """{"outbounds":[{"protocol":"freedom","tag":"direct"}]}"""
    private val sing = """{"inbounds":[{"type":"socks"}],"outbounds":[{"type":"direct","tag":"direct"}]}"""

    @Test fun acceptsOnlyTheExplicitEngineShape() {
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(xray, Core.Xray))
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(sing, Core.SingBox))
        assertEquals(Reason.OutboundKind, ModuleJsonStructure514.check(xray, Core.SingBox))
        assertEquals(Reason.OutboundKind, ModuleJsonStructure514.check(
            """{"outbounds":[{"type":"direct"}]}""", Core.Xray))
    }

    @Test fun rejectsMissingBoundsAndWrongArrayElements() {
        fun expect(why: Reason, json: String, kind: Core = Core.Xray) =
            assertEquals(why, ModuleJsonStructure514.check(json, kind))
        expect(Reason.Empty, "\n\r \t")
        expect(Reason.RootObject, "[$xray]")
        expect(Reason.OutboundsRequired, """{"inbounds":[]}""", Core.SingBox)
        expect(Reason.OutboundsRequired, """{"outbounds":[]}""")
        expect(Reason.OutboundKind, """{"outbounds":[{"protocol":" "}]}""")
        expect(Reason.OutboundObject, """{"outbounds":[1]}""", Core.SingBox)
        expect(Reason.InboundsArray, """{"inbounds":null,"outbounds":[{"protocol":"freedom"}]}""")
        expect(Reason.InboundObject, """{"inbounds":[false],"outbounds":[{"type":"direct"}]}""", Core.SingBox)
        expect(Reason.InboundKind, """{"inbounds":[{"type":9}],"outbounds":[{"type":"direct"}]}""", Core.SingBox)
    }

    @Test fun detectsDecodedAndNestedDuplicateKeys() {
        assertEquals(Reason.DuplicateKey, ModuleJsonStructure514.check(
            """{"outbounds":[{"protocol":"freedom","protoco\u006c":"freedom"}]}""", Core.Xray))
        assertEquals(Reason.DuplicateKey, ModuleJsonStructure514.check(
            """{"outbounds":[{"type":"direct"}],"outbounds":[{"type":"direct"}]}""", Core.SingBox))
        assertEquals(Reason.DuplicateKey, ModuleJsonStructure514.check(
            """{"outbounds":[{"type":"direct","extra":[{"x":1,"x":2}]}]}""", Core.SingBox))
    }

    @Test fun tagDuplicatesArePerDirectionAndBlankTagsDoNotCollide() {
        assertEquals(Reason.DuplicateTag, ModuleJsonStructure514.check(
            """{"outbounds":[{"protocol":"freedom","tag":"copy"},{"protocol":"blackhole","tag":"copy"}]}""", Core.Xray))
        assertEquals(Reason.DuplicateTag, ModuleJsonStructure514.check(
            """{"inbounds":[{"type":"socks","tag":"copy"},{"type":"mixed","tag":"copy"}],"outbounds":[{"type":"direct"}]}""",
            Core.SingBox))
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(
            """{"inbounds":[{"type":"mixed","tag":"local"}],"outbounds":[{"type":"direct","tag":"local"}]}""", Core.SingBox))
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(
            """{"outbounds":[{"type":"direct","tag":" "},{"type":"direct","tag":" "}]}""", Core.SingBox))
        assertEquals(Reason.TagType, ModuleJsonStructure514.check(
            """{"outbounds":[{"type":"direct","tag":1}]}""", Core.SingBox))
    }

    @Test fun rejectsCommentsTrailingDataAndNonJsonNumbers() {
        val invalid = listOf(
            """{/*comment*/"outbounds":[{"type":"direct"}]}""",
            """{"outbounds":[{"type":"direct",}]}""",
            "$sing null",
            """{"outbounds":[{"type":"direct","other":NaN}]}""",
            """{"outbounds":[{"type":"direct","other":01}]}""",
            """{"outbounds":[{"type":"direct","other":'+1'}]}""",
            "\ufeff$sing",
        )
        invalid.forEach { assertEquals(Reason.Malformed, ModuleJsonStructure514.check(it, Core.SingBox)) }
    }

    @Test fun unusedScalarsAreConsumedWithoutRelaxingStrictJson() {
        fun withExtra(raw: String) = sing.dropLast(1) + ",\"extra\":" + raw + "}"
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(
            withExtra("""[null,true,false,-2.5e+4,0,{"value":12}]"""), Core.SingBox))
        for (invalid in listOf("truefalse", "nul", "False", "01", "1e", "1.")) {
            assertEquals(Reason.Malformed, ModuleJsonStructure514.check(withExtra(invalid), Core.SingBox))
        }
    }

    @Test fun countsUtf8BytesExactlyAndRejectsUnpairedInput() {
        val limit = ModuleJsonStructure514.MaxBytes
        val prefix = sing.dropLast(1) + ",\"extra\":\""
        val suffix = "\"}"
        val filler = limit - prefix.length - suffix.length
        val accepted = prefix + "ش".repeat(filler / 2) + "a".repeat(filler % 2) + suffix
        assertEquals(limit, accepted.toByteArray().size)
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(accepted, Core.SingBox))
        assertEquals(Reason.TooLarge, ModuleJsonStructure514.check("$accepted ", Core.SingBox))
        assertEquals(Reason.TooLarge, ModuleJsonStructure514.inputLimit("😀".repeat(limit / 4 + 1)))
        assertEquals(Reason.Malformed, ModuleJsonStructure514.inputLimit("\ud800"))
    }

    @Test fun rejectsDecodedUnpairedSurrogatesButAcceptsValidPairs() {
        val malformed = """{"outbounds":[{"type":"direct","ignored":"\uD800"}]}"""
        val valid = """{"outbounds":[{"type":"direct","ignored":"\uD83D\uDE00"}]}"""
        assertEquals(Reason.Malformed, ModuleJsonStructure514.check(malformed, Core.SingBox))
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(valid, Core.SingBox))
    }

    @Test fun rejectsContainersBeyond32IncludingUnknownFields() {
        fun depth(level: Int) = xray.dropLast(1) + ",\"extra\":" + "[".repeat(level - 1) + "0" + "]".repeat(level - 1) + "}"
        assertEquals(Reason.Passed, ModuleJsonStructure514.check(depth(32), Core.Xray))
        assertEquals(Reason.TooDeep, ModuleJsonStructure514.check(depth(33), Core.Xray))
    }
}
