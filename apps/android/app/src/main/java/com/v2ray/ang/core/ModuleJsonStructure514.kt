package com.v2ray.ang.core

import com.google.gson.Strictness
import com.google.gson.stream.JsonReader
import com.google.gson.stream.JsonToken
import java.io.IOException
import java.io.StringReader

/** Explicitly pasted input only. This offline reader never opens a file or launches a core. */
internal object ModuleJsonStructure514 {
    const val MaxBytes = 256 * 1024
    private const val MaxDepth = 32

    enum class Core(val outboundKey: String) { Xray("protocol"), SingBox("type") }
    enum class Reason {
        Passed, Empty, TooLarge, Malformed, TooDeep, DuplicateKey, RootObject,
        OutboundsRequired, OutboundObject, OutboundKind, InboundsArray, InboundObject, InboundKind, TagType, DuplicateTag,
    }

    private class Rejected(val reason: Reason) : RuntimeException(null, null, false, false)
    private fun reject(reason: Reason): Nothing = throw Rejected(reason)

    /** Counts UTF-8 bytes without a second copy, rejecting invalid UTF-16. */
    fun inputLimit(text: CharSequence): Reason? {
        if (text.length > MaxBytes) return Reason.TooLarge
        var bytes = 0
        var index = 0
        while (index < text.length) {
            val ch = text[index++]
            bytes += when {
                ch.code <= 0x7f -> 1
                ch.code <= 0x7ff -> 2
                ch.isHighSurrogate() -> {
                    if (index >= text.length || !text[index++].isLowSurrogate()) return Reason.Malformed
                    4
                }
                ch.isLowSurrogate() -> return Reason.Malformed
                else -> 3
            }
            if (bytes > MaxBytes) return Reason.TooLarge
        }
        return null
    }

    fun check(text: String, core: Core): Reason {
        inputLimit(text)?.let { return it }
        if (text.firstOrNull() == '\ufeff') return Reason.Malformed
        if (text.all { it == ' ' || it == '\t' || it == '\r' || it == '\n' }) return Reason.Empty
        return try {
            JsonReader(StringReader(text)).use { reader ->
                reader.strictness = Strictness.STRICT
                if (reader.peek() != JsonToken.BEGIN_OBJECT) reject(Reason.RootObject)
                var outboundsSeen = false
                objectFields(reader, 1) { key, depth ->
                    when (key) {
                        "outbounds" -> {
                            if (reader.peek() != JsonToken.BEGIN_ARRAY) reject(Reason.OutboundsRequired)
                            direction(reader, core, depth, isOutbound = true)
                            outboundsSeen = true
                        }
                        "inbounds" -> {
                            if (reader.peek() != JsonToken.BEGIN_ARRAY) reject(Reason.InboundsArray)
                            direction(reader, core, depth, isOutbound = false)
                        }
                        else -> readValue(reader, depth)
                    }
                }
                if (reader.peek() != JsonToken.END_DOCUMENT) reject(Reason.Malformed)
                if (!outboundsSeen) reject(Reason.OutboundsRequired)
                Reason.Passed
            }
        } catch (rejected: Rejected) {
            rejected.reason
        } catch (_: IOException) {
            Reason.Malformed
        } catch (_: IllegalStateException) {
            Reason.Malformed
        } catch (_: NumberFormatException) {
            Reason.Malformed
        }
    }

    /** STRICT Gson checks escape syntax; require decoded string data to be valid Unicode too. */
    private fun scalar(text: String): String {
        var index = 0
        while (index < text.length) {
            val ch = text[index++]
            if (ch.isHighSurrogate()) {
                if (index >= text.length || !text[index++].isLowSurrogate()) reject(Reason.Malformed)
            } else if (ch.isLowSurrogate()) reject(Reason.Malformed)
        }
        return text
    }

    private fun depthOf(depth: Int) {
        if (depth > MaxDepth) reject(Reason.TooDeep)
    }

    private fun objectFields(reader: JsonReader, depth: Int, field: (String, Int) -> Unit) {
        depthOf(depth)
        val seen = HashSet<String>()
        reader.beginObject()
        while (reader.hasNext()) {
            val key = scalar(reader.nextName())
            if (!seen.add(key)) reject(Reason.DuplicateKey)
            field(key, depth + 1)
        }
        reader.endObject()
    }

    private fun direction(reader: JsonReader, core: Core, depth: Int, isOutbound: Boolean) {
        depthOf(depth)
        var hasItem = false
        val tags = HashSet<String>()
        reader.beginArray()
        while (reader.hasNext()) {
            if (reader.peek() != JsonToken.BEGIN_OBJECT) reject(if (isOutbound) Reason.OutboundObject else Reason.InboundObject)
            hasItem = true
            var hasKind = false
            objectFields(reader, depth + 1) { key, child ->
                when {
                    key == "tag" -> {
                        if (reader.peek() != JsonToken.STRING) reject(Reason.TagType)
                        val tag = scalar(reader.nextString())
                        if (tag.isNotBlank() && !tags.add(tag)) reject(Reason.DuplicateTag)
                    }
                    key == core.outboundKey -> {
                        if (reader.peek() != JsonToken.STRING || scalar(reader.nextString()).isBlank()) {
                            reject(if (isOutbound) Reason.OutboundKind else Reason.InboundKind)
                        }
                        hasKind = true
                    }
                    else -> readValue(reader, child)
                }
            }
            if (!hasKind) reject(if (isOutbound) Reason.OutboundKind else Reason.InboundKind)
        }
        reader.endArray()
        if (isOutbound && !hasItem) reject(Reason.OutboundsRequired)
    }

    private fun readValue(reader: JsonReader, depth: Int) {
        when (reader.peek()) {
            JsonToken.BEGIN_OBJECT -> objectFields(reader, depth) { _, child -> readValue(reader, child) }
            JsonToken.BEGIN_ARRAY -> {
                depthOf(depth)
                reader.beginArray()
                while (reader.hasNext()) readValue(reader, depth + 1)
                reader.endArray()
            }
            JsonToken.STRING -> scalar(reader.nextString())
            // peek() already validated the strict scalar token. Consume it without
            // allocating parsed values that an offline shape check never uses.
            JsonToken.NUMBER, JsonToken.BOOLEAN, JsonToken.NULL -> reader.skipValue()
            else -> reject(Reason.Malformed)
        }
    }
}
