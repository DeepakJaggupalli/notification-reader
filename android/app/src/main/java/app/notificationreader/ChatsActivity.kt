package app.notificationreader

import android.os.Bundle
import android.view.Gravity
import android.widget.CheckBox
import android.widget.LinearLayout

class ChatsActivity : Page() {
    private lateinit var app: String
    private lateinit var col: LinearLayout

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        app = intent.getStringExtra("app") ?: return finish()
        col = page("$app chats", back = true)
    }

    override fun onResume() {
        super.onResume()
        if (!isFinishing) show()
    }

    private fun show() {
        col.removeAllViews()
        val key = Store.CHATS + app
        val rule = store.rule(key)
        col.card().toggle(
            "Read every chat", rule.default,
            if (rule.default) "Switch off the chats you do not want. New chats are read." else "Only the chats you switch on are read."
        ) { store.setRule(key, store.rule(key).copy(default = it)); show() }

        val chats = store.names(Store.SEEN + app).sortedBy { it.lowercase() }
        if (chats.isEmpty()) {
            col.line("No chats yet. A chat appears here after its next notification.").setPadding(dp(4), dp(16), dp(4), 0)
            return
        }
        col.line("Give important chats a star. They are read even in quiet times.").setPadding(dp(4), dp(16), dp(4), 0)
        val card = col.card("Chats that sent you something")
        for (c in chats) {
            val row = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
            card.addView(row)
            val star = CheckBox(this).apply {
                setButtonDrawable(R.drawable.star)
                contentDescription = "$c is important"
                isChecked = store.isImportant(app, c)
            }
            row.addView(star, LinearLayout.LayoutParams(dp(48), dp(48)))
            val read = row.toggle(c, store.chatOn(app, c)) {
                store.setRule(key, store.rule(key).with(c, it))
                if (!it) star.isChecked = false
            }
            star.setOnCheckedChangeListener { _, important ->
                store.setImportant(app, c, important)
                read.isChecked = store.chatOn(app, c)
            }
        }
    }
}
