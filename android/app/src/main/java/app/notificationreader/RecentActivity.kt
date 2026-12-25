package app.notificationreader

import android.app.Notification
import android.content.ActivityNotFoundException
import android.content.Intent
import android.os.Bundle
import android.speech.RecognizerIntent
import android.text.format.DateFormat
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.EditText
import android.widget.LinearLayout
import java.util.Date

/** What came in lately: hear it again, catch up on what was missed, or answer. */
class RecentActivity : Page() {
    private lateinit var col: LinearLayout
    /** The box of the open answer window. Spoken words go here. */
    private var answer: EditText? = null

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        col = page("Recent", back = true)
    }

    override fun onStart() {
        super.onStart()
        ReaderService.changed = ::show
        show()
    }

    override fun onStop() {
        ReaderService.changed = null
        super.onStop()
    }

    private fun show() {
        col.removeAllViews()
        val reader = ReaderService.current
        val recent = reader?.recent.orEmpty()
        val missed = reader?.missed.orEmpty().size
        col.line(
            if (recent.isEmpty()) "Nothing yet. New notifications appear here."
            else "Tap one to hear it in full. This list is never saved, so it is empty after a restart."
        ).setPadding(dp(4), 0, dp(4), dp(8))
        if (reader == null || recent.isEmpty()) return
        if (missed > 0) col.action(button("Read what I missed ($missed)", primary = true) { reader.readMissed() })

        val card = col.card()
        for (h in recent) {
            if (h !== recent.first()) card.addView(
                View(this).apply { setBackgroundColor(getColor(R.color.line)) }, LinearLayout.LayoutParams(MATCH_PARENT, dp(1))
            )
            val a = h.what
            val row = card.row { reader.readAgain(a) }
            row.orientation = LinearLayout.HORIZONTAL
            val lines = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(0, dp(10), 0, dp(10)) }
            row.addView(lines, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f))
            fun line(s: String, most: Int, muted: Boolean = true) =
                lines.line(s, muted).apply { shorten(most); setPadding(0, dp(1), 0, dp(1)) }
            val chat = if (a.hidden && !a.isChat && Logic.codeInTitle(a.chat, a.text)) "" else a.chat
            line(listOf(a.app, chat, a.sender).filter(String::isNotBlank).distinct().joinToString(" · "), 1)
            line(if (a.hidden) "A code" else a.text.ifBlank { "No text" }, 3, muted = false)
            val time = DateFormat.getTimeFormat(this).format(Date(h.time))
            line(time + if (h.why == null) " · Read aloud" else " · Not read, because ${h.why}", 2)
            if (h.reply != null) row.addView(
                button("Reply") { reply(reader, a, h.reply) },
                LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = dp(12) }
            )
        }
        col.action(button("Clear this list") { reader.recent.clear(); show() })
    }

    private fun reply(reader: ReaderService, to: Announcement, action: Notification.Action) = ask(
        "Reply to ${to.chat.ifBlank { to.app }}", "This is sent with ${to.app}.", "", "Your answer", ok = "Send",
        more = { box ->
            answer = box
            beside(*listOf("OK", "On my way", "Call you later").map { s -> button(s) { box.setText(s) } }.toTypedArray())
            action(button("Speak instead of typing") { listen() })
        }
    ) { text ->
        if (text.isEmpty()) return@ask
        toast(if (reader.answer(action, text)) "Sent." else "${to.app} does not accept an answer here any more. Open ${to.app} instead.")
    }

    private fun listen() = try {
        @Suppress("DEPRECATION")
        startActivityForResult(
            Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM), 1
        )
    } catch (e: ActivityNotFoundException) { toast("This phone cannot turn speech into text. The keyboard may have a microphone.") }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(code: Int, result: Int, data: Intent?) {
        val said = data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull() ?: return
        answer?.append(said)
    }
}
