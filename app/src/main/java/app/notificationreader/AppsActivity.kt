package app.notificationreader

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.widget.LinearLayout

class AppsActivity : Activity() {
    private lateinit var store: Store
    private lateinit var col: LinearLayout

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        store = Store(this)
        col = page()
        note(col, "Loading apps…")
        Thread {
            val apps = packageManager
                .queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0)
                .map { it.activityInfo.packageName to it.loadLabel(packageManager).toString() }
                .filter { it.first != packageName }
                .distinctBy { it.first }
                .sortedWith(compareBy { it.second.lowercase() })
            runOnUiThread { if (!isDestroyed) show(apps) }
        }.start()
    }

    private fun show(apps: List<Pair<String, String>>) {
        col.removeAllViews()
        note(col, "Every app is read aloud. Switch off the ones you do not want.")
        for ((pkg, name) in apps) {
            lateinit var chats: android.widget.Button
            switchRow(col, name, store.appOn(pkg)) {
                store.toggle(Store.OFF, pkg, !it)
                chats.visibility = if (it) android.view.View.VISIBLE else android.view.View.GONE
            }
            chats = button(col, "Choose chats in $name") {
                startActivity(Intent(this, ChatsActivity::class.java).putExtra("pkg", pkg).putExtra("name", name))
            }
            chats.visibility = if (store.appOn(pkg)) android.view.View.VISIBLE else android.view.View.GONE
        }
    }
}
