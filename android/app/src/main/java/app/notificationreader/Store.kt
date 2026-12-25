package app.notificationreader

import android.content.Context
import android.content.SharedPreferences
import org.json.JSONArray
import org.json.JSONObject
import kotlin.properties.ReadWriteProperty
import kotlin.reflect.KProperty

/** All settings, kept only on this phone. Apps are stored by name so the laptop app can use the same file. */
class Store(ctx: Context) {
    private val p: SharedPreferences =
        ctx.applicationContext.getSharedPreferences("settings", Context.MODE_PRIVATE)

    fun flag(key: String, default: Boolean) = p.getBoolean(key, default)
    fun setFlag(key: String, v: Boolean) = p.edit().putBoolean(key, v).apply()
    fun number(key: String, default: Int) = p.getInt(key, default)
    fun setNumber(key: String, v: Int) = p.edit().putInt(key, v).apply()
    fun names(key: String): Set<String> = p.getStringSet(key, null)?.toSet() ?: emptySet()

    /** Adds a name to a list that is only used to show choices. */
    fun remember(key: String, name: String) {
        val now = names(key)
        if (name.isNotBlank() && name !in now && now.size < 300) p.edit().putStringSet(key, now + name).apply()
    }

    fun rule(key: String) = Rule(flag("$key.default", true), names("$key.on"), names("$key.off"))
    fun setRule(key: String, r: Rule) = p.edit()
        .putBoolean("$key.default", r.default).putStringSet("$key.on", r.on).putStringSet("$key.off", r.off).apply()

    val enabled get() = flag(ENABLED, true)
    /** The user read what this app does with notifications and said yes. Nothing is read before that. */
    val agreed get() = flag(AGREED, false)
    /** Deletes every choice, every name and the yes. */
    fun forget() = p.edit().clear().apply()
    fun appOn(app: String) = rule(APPS).isOn(app)
    fun chatOn(app: String, chat: String) = rule(CHATS + app).isOn(chat) || isImportant(app, chat)
    fun isImportant(app: String, chat: String) = chat in names(IMPORTANT + app)
    fun setImportant(app: String, chat: String, v: Boolean) {
        val now = names(IMPORTANT + app)
        p.edit().putStringSet(IMPORTANT + app, if (v) now + chat else now - chat).apply()
    }

    /** Messages with one of these words are read even in quiet times. */
    var words by text("words")
    /** Messages with one of these words are not read. */
    var skip by text("skip")
    /** Lines such as "brb = be right back". */
    var say by text("say", Logic.SHORT_FORMS)
    /** The name of the chosen voice. Empty: the phone's own choice. */
    var voice by text("voice")
    /** What happened with the last notification, for the main screen. */
    var last by text("last")

    private fun text(key: String, default: String = "") = object : ReadWriteProperty<Store, String> {
        override fun getValue(thisRef: Store, property: KProperty<*>) = p.getString(key, default) ?: default
        override fun setValue(thisRef: Store, property: KProperty<*>, value: String) = p.edit().putString(key, value).apply()
    }

    /** Reading goes on by itself at this time. */
    var pausedUntil: Long
        get() = p.getLong("pausedUntil", 0)
        set(v) = p.edit().putLong("pausedUntil", v).apply()
    val paused get() = System.currentTimeMillis() < pausedUntil

    private var watcher: SharedPreferences.OnSharedPreferenceChangeListener? = null

    /** Calls back with the name of each changed setting, until called with null. */
    fun watch(changed: ((String?) -> Unit)?) {
        watcher?.let(p::unregisterOnSharedPreferenceChangeListener)
        watcher = changed?.let { f -> SharedPreferences.OnSharedPreferenceChangeListener { _, key -> f(key) } }
        watcher?.let(p::registerOnSharedPreferenceChangeListener)
    }

    /** Choices worth copying to the laptop. Which device speaks is left out on purpose. */
    fun export(): String {
        val keys = p.all.keys
        val apps = keys.filter { it.startsWith(CHATS) }.map { it.removePrefix(CHATS).substringBeforeLast('.') }.toSet()
        val starred = keys.filter { it.startsWith(IMPORTANT) }.map { it.removePrefix(IMPORTANT) }
        return Transfer.write(
            Transfer.Data(
                FLAGS.associate { (k, d) -> k to flag(k, d) }, NUMBERS.associate { (k, d) -> k to number(k, d) },
                rule(APPS), apps.associateWith { rule(CHATS + it) }, starred.associateWith { names(IMPORTANT + it) },
                mapOf("words" to words, "skip" to skip, "say" to say)
            )
        )
    }

    /** Throws when the file is not a settings file. Nothing is changed in that case. */
    fun import(json: String) {
        val d = Transfer.read(json)
        d.flags.forEach { (k, v) -> setFlag(k, v) }
        d.numbers.forEach { (k, v) -> setNumber(k, v) }
        setRule(APPS, d.apps)
        d.chats.forEach { (app, r) ->
            setRule(CHATS + app, r)
            (r.on + r.off).forEach { remember(SEEN + app, it) }
        }
        d.important.forEach { (app, chats) ->
            p.edit().putStringSet(IMPORTANT + app, chats).apply()
            chats.forEach { remember(SEEN + app, it) }
        }
        d.texts.forEach { (k, v) -> p.edit().putString(k, v).apply() }
    }

    companion object {
        const val ENABLED = "enabled"
        const val AGREED = "agreed"
        const val APPS = "apps"
        const val CHATS = "chats:"
        const val IMPORTANT = "important:"
        const val SEEN = "seen:"
        const val SENDERS = "senders"
        const val HEADPHONES = "headphones"
        const val SILENT = "silent"
        const val OTP = "otp"
        const val NAME_ONLY = "nameOnly"
        const val SHORT = "short"
        const val NO_EMOJI = "noEmoji"
        const val CALLS = "calls"
        const val USING = "using"
        const val SHAKE = "shake"
        const val SKIP_GROUPS = "skipGroups"
        const val REMIND = "remind"
        const val CATCH_UP = "catchUp"
        const val VOLUME = "volume"
        const val QUIET = "quiet"
        const val QUIET_START = "quietStart"
        const val QUIET_END = "quietEnd"
        const val SPEED = "speed"
        const val LEAVE_CHATS = "leaveChats"
        val FLAGS = listOf(
            OTP to true, HEADPHONES to false, NAME_ONLY to false, SHORT to false, NO_EMOJI to false, QUIET to false,
            SKIP_GROUPS to false, REMIND to false, CATCH_UP to false
        )
        val NUMBERS = listOf(QUIET_START to 22 * 60, QUIET_END to 7 * 60, SPEED to 100, VOLUME to 100)
        /** The smallest and the largest value that makes sense. */
        fun range(number: String) = when (number) { SPEED -> 50..200; VOLUME -> 10..100; else -> 0..1439 }
    }
}

/** The settings file shared by the phone and laptop apps. */
object Transfer {
    /** texts are the lists the user typed. A list the file does not have is not in it. */
    class Data(
        val flags: Map<String, Boolean>, val numbers: Map<String, Int>, val apps: Rule, val chats: Map<String, Rule>,
        val important: Map<String, Set<String>>, val texts: Map<String, String>
    )

    fun write(d: Data): String {
        val settings = JSONObject()
        d.flags.forEach { (k, v) -> settings.put(k, v) }
        d.numbers.forEach { (k, v) -> settings.put(k, v) }
        val chats = JSONObject()
        d.chats.toSortedMap().forEach { (k, v) -> chats.put(k, rule(v)) }
        val important = JSONObject()
        d.important.toSortedMap().forEach { (k, v) -> important.put(k, JSONArray(v.sorted())) }
        val o = JSONObject().put("app", "notification-reader").put("version", 1)
            .put("settings", settings).put("apps", rule(d.apps)).put("chats", chats).put("important", important)
        d.texts.forEach { (k, v) -> o.put(k, v) }
        return o.toString(2)
    }

    fun read(json: String): Data {
        val o = JSONObject(json)
        require(o.optString("app") == "notification-reader") { "Not a Notification Reader file" }
        val s = o.getJSONObject("settings")
        val chats = o.optJSONObject("chats") ?: JSONObject()
        val important = o.optJSONObject("important") ?: JSONObject()
        val typed = o.optJSONObject("typed") ?: JSONObject()
        return Data(
            Store.FLAGS.associate { (k, d) -> k to s.optBoolean(k, d) },
            Store.NUMBERS.associate { (k, d) ->
                k to s.optInt(k, d).coerceIn(Store.range(k))
            },
            rule(o.optJSONObject("apps")),
            chats.keys().asSequence().toList().associateWith { app ->
                val r = rule(chats.optJSONObject(app))
                // The laptop also reads the names typed there, unless it reads every chat. Here they are chats that are switched on.
                if (r.default) r else r.copy(on = r.on + Logic.words(typed.optString(app)))
            },
            important.keys().asSequence().toList().associateWith { names(important, it) },
            listOf("words", "skip", "say").filter(o::has).associateWith(o::getString)
        )
    }

    private fun rule(r: Rule) = JSONObject().put("default", r.default)
        .put("on", JSONArray(r.on.sorted())).put("off", JSONArray(r.off.sorted()))

    private fun rule(o: JSONObject?) =
        if (o == null) Rule() else Rule(o.optBoolean("default", true), names(o, "on"), names(o, "off"))

    private fun names(o: JSONObject, key: String): Set<String> {
        val a = o.optJSONArray(key) ?: return emptySet()
        return (0 until a.length()).map { a.getString(it) }.toSet()
    }
}
