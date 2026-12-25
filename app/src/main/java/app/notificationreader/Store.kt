package app.notificationreader

import android.content.Context

/** All settings, kept only on this phone. */
class Store(ctx: Context) {
    private val p = ctx.applicationContext.getSharedPreferences("settings", Context.MODE_PRIVATE)

    fun flag(key: String, default: Boolean) = p.getBoolean(key, default)
    fun setFlag(key: String, v: Boolean) = p.edit().putBoolean(key, v).apply()
    fun number(key: String, default: Int) = p.getInt(key, default)
    fun setNumber(key: String, v: Int) = p.edit().putInt(key, v).apply()
    fun set(key: String): Set<String> = p.getStringSet(key, null)?.toSet() ?: emptySet()

    fun toggle(key: String, item: String, on: Boolean) {
        val now = set(key)
        if ((item in now) != on)
            p.edit().putStringSet(key, if (on) now + item else now - item).apply()
    }

    val enabled get() = flag(ENABLED, true)
    /** Every app is read unless the user switched it off. */
    fun appOn(pkg: String) = pkg !in set(OFF)
    fun onlyChosen(pkg: String) = flag("only:$pkg", false)
    fun chatOn(pkg: String, chat: String) = !onlyChosen(pkg) || chat in set("on:$pkg")

    companion object {
        const val ENABLED = "enabled"
        const val OFF = "offApps"
        const val HEADPHONES = "headphones"
        const val SILENT = "silent"
        const val OTP = "otp"
        const val NAME_ONLY = "nameOnly"
        const val QUIET = "quiet"
        const val QUIET_START = "quietStart"
        const val QUIET_END = "quietEnd"
        const val SPEED = "speed"
    }
}
