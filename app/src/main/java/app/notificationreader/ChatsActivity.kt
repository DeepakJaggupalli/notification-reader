package app.notificationreader

import android.app.Activity
import android.os.Bundle
import android.widget.LinearLayout

class ChatsActivity : Activity() {
    private lateinit var store: Store
    private lateinit var pkg: String
    private lateinit var col: LinearLayout

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        store = Store(this)
        pkg = intent.getStringExtra("pkg") ?: return finish()
        title = intent.getStringExtra("name")
        col = page()
    }

    override fun onResume() { super.onResume(); if (!isFinishing) show() }

    private fun show() {
        col.removeAllViews()
        val only = store.onlyChosen(pkg)
        switchRow(col, "Only chats I choose", only) { store.setFlag("only:$pkg", it); show() }
        if (!only) { note(col, "Every chat in this app is read aloud."); return }
        val chats = store.set("seen:$pkg").sortedBy { it.lowercase() }
        if (chats.isEmpty()) {
            note(col, "No chats yet. Each chat appears here after its next notification.")
            return
        }
        note(col, "New chats appear here after their first notification.")
        for (c in chats) switchRow(col, c, c in store.set("on:$pkg")) { store.toggle("on:$pkg", c, it) }
    }
}
