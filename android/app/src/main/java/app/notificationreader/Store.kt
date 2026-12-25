package app.notificationreader

import android.content.Context
import android.content.SharedPreferences
import org.json.JSONArray
import org.json.JSONObject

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
    fun appOn(app: String) = rule(APPS).isOn(app)
    fun chatOn(app: String, chat: String) = rule(CHATS + app).isOn(chat)

    private var watcher: SharedPreferences.OnSharedPreferenceChangeListener? = null

    /** Calls back with the name of each changed setting, until called with null. */
    fun watch(changed: ((String?) -> Unit)?) {
        watcher?.let(p::unregisterOnSharedPreferenceChangeListener)
        watcher = changed?.let { f -> SharedPreferences.OnSharedPreferenceChangeListener { _, key -> f(key) } }
        watcher?.let(p::registerOnSharedPreferenceChangeListener)
    }

    var last: String
        get() = p.getString("last", null).orEmpty()
        set(v) = p.edit().putString("last", v).apply()

    /** Choices worth copying to the laptop. Which device speaks is left out on purpose. */
    fun export(): String {
        val apps = p.all.keys.filter { it.startsWith(CHATS) }.map { it.removePrefix(CHATS).substringBeforeLast('.') }.toSet()
        return Transfer.write(
            Transfer.Data(
                FLAGS.associate { (k, d) -> k to flag(k, d) }, NUMBERS.associate { (k, d) -> k to number(k, d) },
                rule(APPS), apps.associateWith { rule(CHATS + it) }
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
    }

    companion object {
        const val ENABLED = "enabled"
        const val APPS = "apps"
        const val CHATS = "chats:"
        const val SEEN = "seen:"
        const val SENDERS = "senders"
        const val HEADPHONES = "headphones"
        const val SILENT = "silent"
        const val OTP = "otp"
        const val NAME_ONLY = "nameOnly"
        const val QUIET = "quiet"
        const val QUIET_START = "quietStart"
        const val QUIET_END = "quietEnd"
        const val SPEED = "speed"
        const val LEAVE_CHATS = "leaveChats"
        val FLAGS = listOf(OTP to true, HEADPHONES to false, NAME_ONLY to false, QUIET to false)
        val NUMBERS = listOf(QUIET_START to 22 * 60, QUIET_END to 7 * 60, SPEED to 100)
    }
}

/** The settings file shared by the phone and laptop apps. */
object Transfer {
    class Data(
        val flags: Map<String, Boolean>, val numbers: Map<String, Int>, val apps: Rule, val chats: Map<String, Rule>
    )

    fun write(d: Data): String {
        val settings = JSONObject()
        d.flags.forEach { (k, v) -> settings.put(k, v) }
        d.numbers.forEach { (k, v) -> settings.put(k, v) }
        val chats = JSONObject()
        d.chats.toSortedMap().forEach { (k, v) -> chats.put(k, rule(v)) }
        return JSONObject().put("app", "notification-reader").put("version", 1)
            .put("settings", settings).put("apps", rule(d.apps)).put("chats", chats).toString(2)
    }

    fun read(json: String): Data {
        val o = JSONObject(json)
        require(o.optString("app") == "notification-reader") { "Not a Notification Reader file" }
        val s = o.getJSONObject("settings")
        val chats = o.optJSONObject("chats") ?: JSONObject()
        return Data(
            Store.FLAGS.associate { (k, d) -> k to s.optBoolean(k, d) },
            Store.NUMBERS.associate { (k, d) ->
                k to s.optInt(k, d).coerceIn(if (k == Store.SPEED) 50..200 else 0..1439)
            },
            rule(o.optJSONObject("apps")),
            chats.keys().asSequence().toList().associateWith { rule(chats.optJSONObject(it)) }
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
