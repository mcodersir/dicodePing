package com.v2ray.ang.core

/** The bundled Go helper writes RFC3339, severity and message to stderr.
 * stderr is a transport for all log levels, not an indication of a failure.
 */
internal object FoxHelperLog {
    enum class Level { DEBUG, INFO, WARN, ERROR }

    private val prefix = Regex("""^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})\s+(DEBUG|INFO|WARN|ERROR)(?:\s|$)""")

    fun level(line: String): Level =
        prefix.find(line)?.groupValues?.get(1)?.let(Level::valueOf) ?: Level.WARN
}
