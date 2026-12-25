package app.notificationreader

/** Plain rules with no Android code, so they can be unit tested. */
object Logic {
    private val codeWord = Regex(
        "\\b(otp|one[- ]?time|code|passcode|password|pin|cvv)\\b|ओटीपी|ఓటీపీ",
        RegexOption.IGNORE_CASE
    )
    private val digits = Regex("(?<!\\d)(\\d{4,8}|\\d{3}[- ]\\d{3})(?!\\d)")
    private val url = Regex("(https?://|www\\.)\\S+", RegexOption.IGNORE_CASE)
    private val counter = Regex("\\s*\\(\\d+ [^)]*\\)\\s*$")

    fun looksLikeOtp(text: String): Boolean =
        digits.containsMatchIn(text) &&
            (codeWord.containsMatchIn(text) || digits.matches(text.trim()))

    /** Minutes since midnight. The range may cross midnight. */
    fun inQuietHours(now: Int, start: Int, end: Int): Boolean = when {
        start == end -> false
        start < end -> now in start until end
        else -> now >= start || now < end
    }

    /** "Family (3 messages)" becomes "Family". */
    fun chatName(raw: String): String = raw.replace(counter, "").trim()

    fun cleanText(text: String): String {
        val t = text.replace(url, "link").replace(Regex("\\s+"), " ").trim()
        return if (t.length > 300) t.take(300) + ", and more" else t
    }

    fun sentence(app: String, chat: String, sender: String, text: String, nameOnly: Boolean): String {
        val who = sender.trim().removePrefix("~").trim()
        val from = when {
            who.isEmpty() && chat.isEmpty() -> app
            who.isEmpty() || who == chat -> "$app, $chat"
            chat.isEmpty() -> "$app, $who"
            else -> "$app, $who in $chat"
        }
        return if (nameOnly || text.isBlank()) from else "$from: ${cleanText(text)}"
    }

    /** Language tag from the script used in the text, or null for the phone's default voice. */
    fun language(text: String): String? {
        for (c in text) when (c.code) {
            in 0x0900..0x097F -> return "hi-IN"
            in 0x0980..0x09FF -> return "bn-IN"
            in 0x0A00..0x0A7F -> return "pa-IN"
            in 0x0A80..0x0AFF -> return "gu-IN"
            in 0x0B80..0x0BFF -> return "ta-IN"
            in 0x0C00..0x0C7F -> return "te-IN"
            in 0x0C80..0x0CFF -> return "kn-IN"
            in 0x0D00..0x0D7F -> return "ml-IN"
        }
        return null
    }
}
