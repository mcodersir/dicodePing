package com.v2ray.ang.util

/** Redacts credential-bearing XDrive payloads before diagnostic logging or export. */
internal object DiagnosticSensitiveFields {
    private val structuredSecret = Regex(
        """((?:\\u0022|\\?")(?:xdriveSettings|secrets)(?:\\u0022|\\?")\s*:\s*)((?:\\u0022|\\?")|\{|\[)""",
        RegexOption.IGNORE_CASE,
    )

    fun redact(text: String): String {
        var match = structuredSecret.find(text) ?: return text
        val safe = StringBuilder(text.length)
        var cursor = 0
        while (true) {
            val start = match.groups[2]!!.range.first
            val embedded = text[match.range.first] == '\\'
            safe.append(text, cursor, start)
                .append(if (embedded) "\\\"[redacted]\\\"" else "\"[redacted]\"")
            cursor = findValueEnd(text, start, embedded)
            match = structuredSecret.find(text, cursor) ?: break
        }
        return safe.append(text, cursor, text.length).toString()
    }

    private fun findValueEnd(text: String, start: Int, embedded: Boolean): Int {
        var cursor = start
        fun read(): Char {
            val value = text[cursor++]
            if (!embedded || value != '\\' || cursor == text.length) return value
            if (text[cursor] == '\\' || text[cursor] == '"') return text[cursor++]
            if (text[cursor] == 'u' && cursor + 5 <= text.length) {
                val digits = text.substring(cursor + 1, cursor + 5)
                if (digits.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }) {
                    cursor += 5
                    return digits.toInt(16).toChar()
                }
            }
            return value
        }

        fun skipString(): Boolean {
            while (cursor < text.length) {
                when (read()) {
                    '\\' -> if (cursor < text.length) read()
                    '"' -> return true
                }
            }
            return false
        }

        val opening = read()
        if (opening == '"') {
            skipString()
            return cursor
        }
        val closers = ArrayDeque<Char>()
        closers.addLast(if (opening == '{') '}' else ']')
        while (cursor < text.length) {
            when (val value = read()) {
                '"' -> if (!skipString()) return text.length
                '{' -> closers.addLast('}')
                '[' -> closers.addLast(']')
                '}', ']' -> {
                    if (closers.removeLast() != value) return text.length
                    if (closers.isEmpty()) return cursor
                }
            }
        }
        // Diagnostic excerpts may end midway through a payload: redact the
        // remainder instead of disclosing the partial credential value.
        return text.length
    }
}
