package app.notificationreader

import android.content.Intent
import android.graphics.drawable.Drawable
import android.os.Bundle
import android.view.View
import android.widget.LinearLayout

class AppsActivity : Page() {
    private lateinit var col: LinearLayout
    private var apps: Map<String, Drawable?> = emptyMap()

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        col = page("Apps and chats", back = true)
        col.line("Loading apps…")
        Thread {
            val pm = packageManager
            val found = pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)
                .map { it.activityInfo.applicationInfo }
                .filter { it.packageName != packageName }
                .associate { pm.getApplicationLabel(it).toString().trim() to pm.getApplicationIcon(it) }
            runOnUiThread { if (!isDestroyed) { apps = found; show() } }
        }.start()
    }

    private fun show() {
        col.removeAllViews()
        val rule = store.rule(Store.APPS)
        col.card().toggle(
            "Read every app", rule.default,
            if (rule.default) "Switch off the apps you do not want." else "Only the apps you switch on are read."
        ) { store.setRule(Store.APPS, store.rule(Store.APPS).copy(default = it)); show() }

        val senders = store.names(Store.SENDERS)
        section("Sent you notifications", senders)
        section(if (senders.isEmpty()) "Apps on this phone" else "Other apps", apps.keys - senders)
    }

    private fun section(title: String, names: Set<String>) {
        if (names.isEmpty()) return
        val card = col.card(title)
        for (name in names.sortedBy { it.lowercase() }) {
            lateinit var chats: View
            card.toggle(name, store.appOn(name), icon = apps[name]) {
                store.setRule(Store.APPS, store.rule(Store.APPS).with(name, it))
                chats.visibility = if (it) View.VISIBLE else View.GONE
            }
            chats = card.action(button("Choose chats in $name") {
                startActivity(Intent(this, ChatsActivity::class.java).putExtra("app", name))
            })
            // Chats are only known after the first notification.
            if (name !in store.names(Store.SENDERS)) card.removeView(chats)
            chats.visibility = if (store.appOn(name)) View.VISIBLE else View.GONE
        }
    }
}
