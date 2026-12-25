package app.notificationreader

/** One notification, ready to be spoken. */
data class Announcement(
    val app: String,
    val chat: String,
    val sender: String,
    val text: String,
    val nameOnly: Boolean = false,
    val hidden: Boolean = false,
    /** Messages of one chat belong together. Other notifications do not. */
    val isChat: Boolean = false,
    /** The user asked for this one, so it is read in full even when messages are kept short. */
    val asked: Boolean = false,
    /** Goes before everything else that waits. */
    val important: Boolean = false,
    /** Someone is calling now: the sender. The app is empty for normal phone calls. */
    val isCall: Boolean = false
)

/** How the user wants things to be said. say holds words that are said in another way. */
data class SpeechStyle(val short: Boolean = false, val emojis: Boolean = true, val say: Map<String, String> = emptyMap())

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

/** Notices that the phone is shaken: strong moves to and fro, quickly after each other. */
class Shake {
    private var x = 0f
    private var y = 0f
    private var z = 0f
    private var turns = 0
    private var last = 0L

    /** Takes one measurement in m/s². True when it completes a shake. */
    fun moved(nx: Float, ny: Float, nz: Float, now: Long): Boolean {
        if (nx * nx + ny * ny + nz * nz < STRONG * STRONG) return false
        if (now - last > 500) turns = 0
        // Walking and running push in one direction. Shaking turns around.
        if (turns > 0 && nx * x + ny * y + nz * z >= 0) return false
        x = nx
        y = ny
        z = nz
        last = now
        turns++
        if (turns < 4) return false
        turns = 0
        return true
    }

    private companion object { const val STRONG = 20f } // about twice the pull of the earth
}

/** Plain rules with no Android code. shared/cases.json lists what they must do. */
object Logic {
    private const val EMOJI = "[\\x{1F000}-\\x{1FBFF}\\x{2600}-\\x{27BF}\\x{2B00}-\\x{2BFF}]"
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
    private val sentenceEnd = Regex("[.!?।](?= )")
    private val aboutCall = Regex("\\b(incoming|calling)\\b|\\bcall\\W*$", RegexOption.IGNORE_CASE)
    /** Dialers put invisible direction marks around numbers. */
    private val phoneNumber = Regex("[+0-9 ()./\\-\\x{A0}\\x{200E}\\x{200F}\\x{202A}-\\x{202E}\\x{2066}-\\x{2069}]+")
    private const val WORD_START = "(?<![\\p{L}\\p{N}])"
    private const val WORD_END = "(?![\\p{L}\\p{N}])"
    private const val LIMIT = 1000
    private const val SHORT = 160

    private val chatApps = setOf(
        "whatsapp", "whatsapp business", "telegram", "telegram desktop", "telegram x", "signal", "messenger",
        "facebook messenger", "instagram", "discord", "slack", "microsoft teams", "teams", "skype", "google chat",
        "chat", "snapchat", "messages", "google messages", "phone link", "viber", "line", "wechat", "arattai"
    )

    /** Short forms from chats that a voice would spell letter by letter. The user can change this list. */
    val SHORT_FORMS = """
        abt = about
        b4 = before
        bcoz = because
        bcz = because
        brb = be right back
        btw = by the way
        cuz = because
        gm = good morning
        gn = good night
        gr8 = great
        hbd = happy birthday
        idk = I don't know
        lmk = let me know
        msg = message
        nvm = never mind
        omw = on my way
        pls = please
        plz = please
        ppl = people
        sry = sorry
        thx = thanks
        tmrw = tomorrow
        ttyl = talk to you later
        ty = thank you
        wbu = what about you
        wyd = what are you doing
    """.trimIndent()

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

    /** The words someone typed, separated by commas. */
    fun words(typed: String): List<String> =
        typed.split(',', ';', '\n').map(String::trim).filter(String::isNotEmpty).distinctBy(String::lowercase).take(50)

    private fun anyOf(words: Collection<String>) =
        words.sortedByDescending(String::length).joinToString("|", "(", ")") { Regex.escape(it) }

    /** True when the text has one of the words, as a whole word. */
    fun hasWord(text: String, words: List<String>): Boolean =
        words.isNotEmpty() && Regex(WORD_START + anyOf(words) + WORD_END, RegexOption.IGNORE_CASE).containsMatchIn(text)

    /** Lines such as "brb = be right back". */
    fun sayAs(typed: String): Map<String, String> = typed.lines().map { it.split('=', limit = 2).map(String::trim) }
        .filter { it.size == 2 && it[0].isNotEmpty() }.associate { it[0].lowercase() to it[1] }

    /** Says the words of the list in the other way. "500 gm" is a weight and "GM" can be a name, so those stay. */
    private fun replaceWords(text: String, say: Map<String, String>): String =
        if (say.isEmpty()) text
        else Regex(WORD_START + "(?<![0-9] )" + anyOf(say.keys) + WORD_END, RegexOption.IGNORE_CASE).replace(text) {
            val word = it.value
            if (word.length < 3 && word == word.uppercase()) word else say[word.lowercase()] ?: word
        }

    /** short keeps only the start. emojis = false leaves them out. */
    fun cleanText(text: String, short: Boolean = false, emojis: Boolean = true): String {
        val plain = text.replace(url, "link").replace(marks, "")
        val t = (if (emojis) plain.replace(sameEmoji, "$1") else plain.replace(emojiRun, " ")).replace(space, " ").trim()
        if (t.isEmpty()) return if (emojis) text.trim() else "an emoji"
        val limit = if (short) SHORT else LIMIT
        if (t.length <= limit) return t
        val end = if (short) sentenceEnd.findAll(t.take(limit + 1)).lastOrNull()?.range?.first ?: 0 else 0
        val cut = if (end >= limit / 3) end else t.lastIndexOf(' ', limit).takeIf { it > limit / 2 } ?: limit
        return t.take(cut) + ", and more"
    }

    /** Names are read without decoration, unless decoration is all there is. */
    private fun cleanName(name: String): String {
        val n = name.trim().removePrefix("~").trim()
        return n.replace(emojiRun, "").replace("\uFE0F", "").replace(space, " ").trim().ifEmpty { n }
    }

    /**
     * The words to speak. canSpeak says whether the device has a voice for a language.
     * before is what was spoken just now: the same chat is not named again, nor the same person.
     */
    fun sentence(
        a: Announcement, before: Announcement? = null, style: SpeechStyle = SpeechStyle(), canSpeak: (String) -> Boolean
    ): String {
        fun readable(s: String) = language(s)?.let(canSpeak) ?: true
        fun usable(s: String) = readable(s) && !(a.hidden && digits.containsMatchIn(s))
        fun name(s: String) = cleanName(s).let { style.say[it.lowercase()] ?: it }
        if (a.isCall) return calling(name(a.sender).takeIf(::readable).orEmpty(), a.app)
        val app = name(a.app).ifBlank { "Notification" }
        val chat = name(a.chat).takeIf { usable(it) && !it.equals(app, ignoreCase = true) }.orEmpty()
        val who = name(a.sender).takeIf { usable(it) && it != chat }.orEmpty()
        val from = when {
            who.isEmpty() && chat.isEmpty() -> app
            who.isEmpty() -> "$app, $chat"
            chat.isEmpty() -> "$app, $who"
            else -> "$app, $who in $chat"
        }
        val sameChat = before != null && a.isChat && before.app == a.app && before.chat == a.chat
        val lead = when {
            sameChat && before!!.sender == a.sender -> ""
            sameChat && who.isNotEmpty() -> "$who: "
            else -> "$from: "
        }
        return when {
            a.hidden -> "${lead}a code, not read aloud"
            a.nameOnly || a.text.isBlank() -> from
            !readable(a.text) -> "${lead}message in ${languageName(language(a.text))}"
            else -> lead + cleanText(
                if (a.isChat) replaceWords(a.text, style.say) else a.text, style.short && !a.asked, style.emojis
            )
        }
    }

    /** Takes the next one to speak. With short, many waiting messages of one chat become one sentence. */
    fun next(queue: MutableList<Announcement>, short: Boolean): Announcement {
        val a = queue.removeAt(0)
        if (!short || !a.isChat || a.asked) return a
        val more = queue.filter { it.isChat && !it.asked && it.app == a.app && it.chat == a.chat }
        if (more.size < 3) return a
        queue.removeAll(more)
        return a.copy(sender = "", text = "${more.size + 1} messages", nameOnly = false, hidden = false)
    }

    /** The line with the name. Phones do not agree on which one that is. */
    fun caller(title: String, text: String): String =
        listOf(title, text).firstOrNull { it.isNotBlank() && !aboutCall.containsMatchIn(it) }.orEmpty()

    private fun calling(name: String, app: String): String {
        val number = name.filter(Char::isDigit)
        val who = when {
            name.isNotEmpty() && !phoneNumber.matches(name) -> name
            number.length >= 4 -> "A number ending in " + number.takeLast(4).toList().joinToString(" ")
            else -> "Someone"
        }
        return "$who is calling" + if (app.isEmpty()) "" else " on $app"
    }

    /** What was missed, counted by app: one name for each notification. */
    fun missed(apps: List<String>): String {
        val counts = apps.groupingBy { it }.eachCount().entries.sortedByDescending { it.value }.map { "${it.value} from ${it.key}" }
        if (counts.size == 1) return "You missed ${apps.size} notifications from ${apps[0]}"
        val shown = if (counts.size > 4) counts.take(3) + "some from other apps" else counts
        return "You missed ${apps.size} notifications: " + shown.dropLast(1).joinToString(", ") + " and " + shown.last()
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
