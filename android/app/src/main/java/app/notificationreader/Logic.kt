package app.notificationreader

/** One notification, ready to be spoken. */
data class Announcement(
    val app: String,
    val chat: String,
    val sender: String,
    val text: String,
    val nameOnly: Boolean = false,
    val hidden: Boolean = false
)

/** An on/off choice for many names: a default, and a list of exceptions for each default. */
data class Rule(
    val default: Boolean = true,
    val on: Set<String> = emptySet(),
    val off: Set<String> = emptySet()
) {
    fun isOn(name: String) = if (default) name !in off else name in on
    fun with(name: String, value: Boolean) = when {
        default -> copy(off = if (value) off - name else off + name)
        else -> copy(on = if (value) on + name else on - name)
    }
}

/** Remembers recent alerts, so the same alert posted again and again is read once. */
class Repeats(private val windowMs: Long = 10 * 60_000L) {
    private val last = HashMap<String, Long>()
    fun seen(key: String, now: Long): Boolean {
        last.values.removeAll { now - it > windowMs }
        return last.put(key, now) != null
    }
}

/** Plain rules with no Android code. shared/cases.json lists what they must do. */
object Logic {
    private const val EMOJI = "[\\x{1F000}-\\x{1FBFF}\\x{2600}-\\x{27BF}]"
    private val codeWord = Regex(
        "(?<![A-Za-z])(otps?|codes?|passcodes?|passwords?|pins?|cvv)(?![A-Za-z])" +
            "|ओटीपी|कोड|ఓటీపీ|ఓటిపి|కోడ్|ஓடிபி|ಒಟಿಪಿ|ಕೋಡ್|ഒടിപി|ওটিপি|ઓટીપી|ਓਟੀਪੀ",
        RegexOption.IGNORE_CASE
    )
    private val digits = Regex("(?<![0-9])([0-9]{4,8}|[0-9]{3}[- ][0-9]{3,4}|[0-9](?: [0-9]){3,7})(?![0-9])")
    private val bareCode = Regex("\\s*[0-9]{3}[- ]?[0-9]{3}\\s*")
    private val url = Regex("(https?://|www\\.)\\S+", RegexOption.IGNORE_CASE)
    private val counter = Regex("\\s*\\([0-9]+ [^)]*\\)\\s*$")
    private val marks = Regex("(?<![\\p{L}\\p{N}_*~])[*_~]+(?=\\S)|(?<=\\S)[*_~]+(?![\\p{L}\\p{N}_*~])")
    private val sameEmoji = Regex("($EMOJI\\x{FE0F}?)\\1+")
    private val emojiRun = Regex("$EMOJI(?:$EMOJI|\\x{FE0F}|\\x{200D})*")
    private val space = Regex("\\s+")
    private const val LIMIT = 1000

    private val chatApps = setOf(
        "whatsapp", "whatsapp business", "telegram", "telegram desktop", "telegram x", "signal", "messenger",
        "facebook messenger", "instagram", "discord", "slack", "microsoft teams", "teams", "skype", "google chat",
        "chat", "snapchat", "messages", "google messages", "phone link", "viber", "line", "wechat", "arattai"
    )

    private fun hasCode(text: String) =
        bareCode.matches(text) || (codeWord.containsMatchIn(text) && digits.containsMatchIn(text))

    /** True when the notification carries an OTP or similar code. A chat's name is not part of the message. */
    fun hidesCode(title: String, text: String, isChat: Boolean): Boolean =
        hasCode(text) || !isChat &&
            (hasCode(title) || codeWord.containsMatchIn(title) && digits.containsMatchIn(text))

    /** Minutes since midnight. The range may cross midnight. */
    fun inQuietHours(now: Int, start: Int, end: Int): Boolean = when {
        start == end -> false
        start < end -> now in start until end
        else -> now >= start || now < end
    }

    /** "Family (3 messages)" becomes "Family". */
    fun chatName(raw: String): String = raw.replace(counter, "").trim()

    fun cleanText(text: String): String {
        val t = text.replace(url, "link").replace(marks, "").replace(sameEmoji, "$1").replace(space, " ").trim()
        if (t.length <= LIMIT) return t
        val cut = t.lastIndexOf(' ', LIMIT).takeIf { it > LIMIT / 2 } ?: LIMIT
        return t.take(cut) + ", and more"
    }

    /** Names are read without decoration, unless decoration is all there is. */
    private fun cleanName(name: String): String {
        val n = name.trim().removePrefix("~").trim()
        return n.replace(emojiRun, "").replace("\uFE0F", "").replace(space, " ").trim().ifEmpty { n }
    }

    /** The words to speak. canSpeak says whether the device has a voice for a language. */
    fun sentence(a: Announcement, canSpeak: (String) -> Boolean): String {
        fun readable(s: String) = language(s)?.let(canSpeak) ?: true
        fun usable(s: String) = readable(s) && !(a.hidden && digits.containsMatchIn(s))
        val app = a.app.ifBlank { "Notification" }
        val chat = cleanName(a.chat).takeIf { usable(it) && !it.equals(app, ignoreCase = true) }.orEmpty()
        val who = cleanName(a.sender).takeIf { usable(it) && it != chat }.orEmpty()
        val from = when {
            who.isEmpty() && chat.isEmpty() -> app
            who.isEmpty() -> "$app, $chat"
            chat.isEmpty() -> "$app, $who"
            else -> "$app, $who in $chat"
        }
        return when {
            a.hidden -> "$from: a code, not read aloud"
            a.nameOnly || a.text.isBlank() -> from
            !readable(a.text) -> "$from: message in ${languageName(language(a.text))}"
            else -> "$from: ${cleanText(a.text)}"
        }
    }

    /** Language tag from the script used in the text, or null for the device's default voice. */
    fun language(text: String): String? {
        for (c in text) when (c.code) {
            in 0x0900..0x097F -> return "hi-IN"
            in 0x0980..0x09FF -> return "bn-IN"
            in 0x0A00..0x0A7F -> return "pa-IN"
            in 0x0A80..0x0AFF -> return "gu-IN"
            in 0x0B00..0x0B7F -> return "or-IN"
            in 0x0B80..0x0BFF -> return "ta-IN"
            in 0x0C00..0x0C7F -> return "te-IN"
            in 0x0C80..0x0CFF -> return "kn-IN"
            in 0x0D00..0x0D7F -> return "ml-IN"
            in 0x0600..0x06FF -> return "ur-IN"
        }
        return null
    }

    private fun languageName(tag: String?) = when (tag) {
        "hi-IN" -> "Hindi"
        "bn-IN" -> "Bengali"
        "pa-IN" -> "Punjabi"
        "gu-IN" -> "Gujarati"
        "or-IN" -> "Odia"
        "ta-IN" -> "Tamil"
        "te-IN" -> "Telugu"
        "kn-IN" -> "Kannada"
        "ml-IN" -> "Malayalam"
        "ur-IN" -> "Urdu"
        else -> "another language"
    }

    /** Apps people often have on both the phone and the laptop. */
    fun isChatApp(app: String) = app.trim().lowercase() in chatApps
}
