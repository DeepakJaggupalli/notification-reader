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
    @Test fun quietHours() = objects("quiet").forEach {
        assertEquals(it.toString(), it.getBoolean("quiet"), Logic.inQuietHours(it.getInt("now"), it.getInt("start"), it.getInt("end")))
    }
    @Test fun names() = pairs("names").forEach { assertEquals(it.getString(1), Logic.chatName(it.getString(0))) }
    @Test fun clean() = pairs("clean").forEach { assertEquals(it.getString(1), Logic.cleanText(it.getString(0))) }
    @Test fun languages() = pairs("languages").forEach { assertEquals(it.getString(1), Logic.language(it.getString(0)).orEmpty()) }
    @Test fun chatApps() = pairs("chatApps").forEach { assertEquals(it.getString(0), it.getBoolean(1), Logic.isChatApp(it.getString(0))) }
    @Test fun sentences() = objects("sentences").forEach {
        val a = Announcement(
            it.getString("app"), it.getString("chat"), it.getString("sender"), it.getString("text"),
            it.optBoolean("nameOnly"), it.optBoolean("hidden")
        )
        val voices = strings(it.optJSONArray("voices"))
        assertEquals(it.getString("say"), Logic.sentence(a) { tag -> tag in voices })
    }
    @Test fun rules() = objects("rules").forEach {
        val r = Rule(it.getBoolean("default"), strings(it.getJSONArray("on")).toSet(), strings(it.getJSONArray("off")).toSet())
        val name = it.getString("name")
        assertEquals(it.toString(), it.getBoolean("is"), r.isOn(name))
        assertFalse(r.with(name, false).isOn(name))
        assertTrue(r.with(name, false).with(name, true).isOn(name))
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
        assertEquals(mapOf("otp" to false, "headphones" to true, "nameOnly" to true, "quiet" to true), d.flags)
        assertEquals(mapOf("quietStart" to 1350, "quietEnd" to 390, "speed" to 125), d.numbers)
        assertEquals(Rule(true, emptySet(), setOf("YouTube")), d.apps)
        assertEquals(Rule(false, setOf("Family", "రవి"), emptySet()), d.chats["Telegram"])
        val again = Transfer.read(Transfer.write(d))
        assertEquals(d.flags, again.flags); assertEquals(d.numbers, again.numbers)
        assertEquals(d.apps, again.apps); assertEquals(d.chats, again.chats)
    }
    @Test fun otherFilesAreRefused() {
        for (bad in listOf("", "hello", "{}", "[]", "{\"app\":\"other\",\"settings\":{}}"))
            assertThrows(bad, Exception::class.java) { Transfer.read(bad) }
    }
}
