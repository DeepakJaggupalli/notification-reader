package app.notificationreader

import android.app.AlertDialog
import android.os.Bundle

/** The privacy policy, the same text as on the web, and the way to take the agreement back. */
class PrivacyActivity : Page() {
    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        val col = page("Privacy policy", back = true)
        var part = col
        for (s in assets.open("privacy.md").bufferedReader().readLines().drop(1)) when {
            s.startsWith("## ") -> part = col.card(s.drop(3))
            s.startsWith("- ") -> part.line("•  ${s.drop(2)}")
            s.isNotBlank() -> part.line(s)
        }
        col.action(button("Delete everything and stop") { forget() })
    }

    private fun forget() {
        AlertDialog.Builder(this).setTitle("Delete everything and stop?")
            .setMessage("This deletes your settings and all names of apps and chats in this app, and nothing is read any more. After that you can also switch off the access in Android's settings.")
            .setPositiveButton("Delete") { _, _ ->
                store.forget()
                ReaderService.current?.forget()
                if (accessAllowed()) openAccess()
                finish()
            }
            .setNegativeButton("Cancel", null).show()
    }
}
