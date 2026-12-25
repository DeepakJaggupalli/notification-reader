package app.notificationreader

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import java.io.File

class LogicTest {
    private val shared = File("../../shared")
    private val cases = JSONObject(File(shared, "cases.json").readText())
    private fun objects(key: String) = cases.getJSONArray(key).let { a -> (0 until a.length()).map(a::getJSONObject) }
        .also { assertTrue(key, it.isNotEmpty()) }
    private fun pairs(key: String) = cases.getJSONArray(key).let { a -> (0 until a.length()).map(a::getJSONArray) }
        .also { assertTrue(key, it.isNotEmpty()) }
    private fun strings(a: JSONArray?) = (0 until (a?.length() ?: 0)).map { a!!.getString(it) }

    @Test fun codes() = objects("codes").forEach {
        assertEquals(it.toString(), it.getBoolean("hidden"), Logic.hidesCode(it.getString("title"), it.getString("text"), it.getBoolean("chat")))
    }
    @Test fun titles() = objects("titles").forEach {
        assertEquals(it.toString(), it.getBoolean("code"), Logic.codeInTitle(it.getString("title"), it.getString("text")))
    }
    @Test fun quietHours() = objects("quiet").forEach {
        assertEquals(it.toString(), it.getBoolean("quiet"), Logic.inQuietHours(it.getInt("now"), it.getInt("start"), it.getInt("end")))
    }
    @Test fun names() = pairs("names").forEach { assertEquals(it.getString(1), Logic.chatName(it.getString(0))) }
    @Test fun clean() = pairs("clean").forEach { assertEquals(it.getString(1), Logic.cleanText(it.getString(0))) }
    @Test fun languages() = pairs("languages").forEach { assertEquals(it.getString(1), Logic.language(it.getString(0)).orEmpty()) }
    @Test fun chatApps() = pairs("chatApps").forEach { assertEquals(it.getString(0), it.getBoolean(1), Logic.isChatApp(it.getString(0))) }
    private fun announcement(o: JSONObject) = Announcement(
        o.getString("app"), o.getString("chat"), o.getString("sender"), o.optString("text"),
        o.optBoolean("nameOnly"), o.optBoolean("hidden"), o.optBoolean("isChat"), o.optBoolean("asked")
    )
    @Test fun sentences() = objects("sentences").forEach {
        val voices = strings(it.optJSONArray("voices"))
        val style = SpeechStyle(it.optBoolean("short"), !it.optBoolean("noEmoji"), Logic.sayAs(it.optString("saying")))
        val before = it.optJSONObject("after")?.let(::announcement)
        assertEquals(it.getString("say"), Logic.sentence(announcement(it), before, style) { tag -> tag in voices })
    }
    @Test fun shortForms() = assertEquals(strings(cases.getJSONArray("shortForms")), Logic.SHORT_FORMS.lines())
    @Test fun typedWords() = pairs("typed").forEach { assertEquals(strings(it.getJSONArray(1)), Logic.words(it.getString(0))) }
    @Test fun words() = objects("words").forEach {
        assertEquals(it.toString(), it.getBoolean("has"), Logic.hasWord(it.getString("text"), strings(it.getJSONArray("words"))))
    }
    @Test fun queues() = objects("queues").forEach {
        val list = it.getJSONArray("queue")
        val queue = (0 until list.length()).map { i ->
            val (app, chat, sender, text) = strings(list.getJSONArray(i))
            Announcement(app, chat, sender, text, isChat = app == "WhatsApp", asked = it.optBoolean("asked"), important = it.optInt("important", -1) == i)
        }.toMutableList()
        assertEquals(it.getString("about"), it.getString("next"), Logic.sentence(Logic.next(queue, it.getBoolean("short"))) { true })
        assertEquals(it.getString("about"), it.getInt("left"), queue.size)
    }
    @Test fun joinedMessages() {
        val queue = (1..4).map { Announcement("WhatsApp", "Family", "Ravi", "part $it", isChat = true, ids = listOf(it)) }.toMutableList()
        assertEquals(listOf(1, 2, 3, 4), Logic.next(queue, short = true).ids)
    }
    @Test fun missed() = objects("missed").forEach { assertEquals(it.getString("say"), Logic.missed(strings(it.getJSONArray("apps")))) }
    @Test fun callers() {
        assertEquals("Ravi", Logic.caller("Ravi", "Incoming voice call"))
        assertEquals("Ravi", Logic.caller("Incoming call", "Ravi"))
        assertEquals("Call Center", Logic.caller("Call Center", "Incoming call"))
        assertEquals("", Logic.caller("Incoming call", "WhatsApp voice call"))
        fun say(who: String, app: String = "") = Logic.sentence(Announcement(app, "", who, "", isCall = true)) { false }
        assertEquals("Ravi is calling", say("Ravi 😎"))
        assertEquals("Ravi is calling on WhatsApp", say("Ravi", "WhatsApp"))
        assertEquals("A number ending in 0 1 0 0 is calling", say("+91 98765 40100"))
        assertEquals("A number ending in 0 1 0 0 is calling", say("\u202A(555) 555-0100\u202C"))
        assertEquals("Someone is calling", say(""))
        assertEquals("Someone is calling", say("రవి"))
    }
    @Test fun shaking() {
        fun shaken(vararg moves: Triple<Float, Float, Long>): Boolean {
            val shake = Shake()
            return moves.any { (x, z, time) -> shake.moved(x, 0f, z, time) }
        }
        val there = 25f
        val back = -25f
        assertTrue(shaken(Triple(there, 9.8f, 0), Triple(back, 9.8f, 100), Triple(there, 9.8f, 200), Triple(back, 9.8f, 300)))
        assertFalse("too slow", shaken(Triple(there, 9.8f, 0), Triple(back, 9.8f, 600), Triple(there, 9.8f, 1200), Triple(back, 9.8f, 1800)))
        assertFalse("steps", shaken(*Array(20) { Triple(if (it % 2 == 0) 3f else -3f, 26f, it * 200L) }))
        assertFalse("too soft", shaken(*Array(20) { Triple(if (it % 2 == 0) 8f else -8f, 9.8f, it * 100L) }))
    }
    @Test fun rules() = objects("rules").forEach {
        val r = Rule(it.getBoolean("default"), strings(it.getJSONArray("on")).toSet(), strings(it.getJSONArray("off")).toSet())
        val name = it.getString("name")
        assertEquals(it.toString(), it.getBoolean("is"), r.isOn(name))
        assertFalse(r.with(name, false).isOn(name))
        assertTrue(r.with(name, false).with(name, true).isOn(name))
    }
    /** Nothing else is read while the app looks at a text, so a strange one must not take minutes. */
    @Test fun strangeTextsAreQuick() {
        val began = System.nanoTime()
        for (start in listOf("verification", "password", "your code is", "the code", "code for", "cvv", "enter", "https://", "~", "(3"))
            for (part in listOf(" ", "a", "9", "a ", "9 ", ": ", "- ", "*", "😀", "అ ")) {
                val text = start + part.repeat(2000) + "x"
                Logic.hidesCode(text, text, false)
                Logic.sentence(Announcement(Logic.chatName(text), text, "", text, hidden = true, isChat = true)) { true }
                val style = SpeechStyle(true, false, Logic.sayAs(Logic.SHORT_FORMS))
                Logic.sentence(Announcement("WhatsApp", "Family", "", text, isChat = true), null, style) { false }
                assertTrue("'$start' and many '$part' took too long", System.nanoTime() - began < 30_000_000_000)
            }
    }
    @Test fun longTextIsCutAtAWord() {
        val s = Logic.cleanText("word ".repeat(400))
        assertTrue(s.length <= 1010)
        assertTrue(s, s.endsWith("word, and more"))
    }
    @Test fun repeats() {
        val r = Repeats(1000)
        assertFalse(r.seen("a", 0))
        assertTrue(r.seen("a", 900))
        assertTrue(r.seen("a", 1800))
        assertFalse(r.seen("b", 1800))
        assertFalse(r.seen("a", 3000))
    }
    @Test fun settingsFile() {
        val d = Transfer.read(File(shared, "settings-example.json").readText())
        assertEquals(Store.FLAGS.associate { (key, default) -> key to !default }, d.flags) // the example changes every choice
        assertEquals(mapOf("quietStart" to 1350, "quietEnd" to 390, "speed" to 125, "volume" to 80), d.numbers)
        assertEquals(mapOf("WhatsApp" to setOf("Family", "Mom")), d.important)
        assertEquals(mapOf("words" to "urgent, Ravi", "skip" to "sale", "say" to "brb = be right back"), d.texts)
        assertEquals(Rule(true, emptySet(), setOf("YouTube")), d.apps)
        assertEquals(Rule(false, setOf("Family", "రవి"), emptySet()), d.chats["Telegram"])
        val again = Transfer.read(Transfer.write(d))
        assertEquals(d.flags, again.flags); assertEquals(d.numbers, again.numbers)
        assertEquals(d.apps, again.apps); assertEquals(d.chats, again.chats)
        assertEquals(d.important, again.important); assertEquals(d.texts, again.texts)
    }
    @Test fun oldSettingsFile() {
        val d = Transfer.read("""{"app": "notification-reader", "version": 1, "settings": {"otp": false, "speed": 900}}""")
        assertEquals(Store.FLAGS.toMap() + ("otp" to false), d.flags)
        assertEquals(200, d.numbers["speed"])
        assertEquals(100, d.numbers["volume"])
        assertTrue("nothing the file does not have is changed", d.important.isEmpty() && d.texts.isEmpty() && d.chats.isEmpty())
    }
    @Test fun namesTypedOnTheLaptop() {
        val d = Transfer.read("""{"app": "notification-reader", "version": 1, "settings": {},
            "chats": {"WhatsApp": {"default": false, "on": ["Office"]}, "Outlook": {"default": true}, "Teams": {"default": false}},
            "typed": {"WhatsApp": "Family, Ravi", "Outlook": "Boss"}}""")
        assertEquals(Rule(false, setOf("Office", "Family", "Ravi")), d.chats["WhatsApp"])
        assertEquals("every sender is read anyway", Rule(), d.chats["Outlook"])
        assertEquals(Rule(false), d.chats["Teams"])
    }
    @Test fun otherFilesAreRefused() {
        for (bad in listOf("", "hello", "{}", "[]", "{\"app\":\"other\",\"settings\":{}}"))
            assertThrows(bad, Exception::class.java) { Transfer.read(bad) }
    }
}
