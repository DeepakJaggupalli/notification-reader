package app.notificationreader

import android.app.Notification
import android.content.ActivityNotFoundException
import android.content.Intent
import android.os.Bundle
import android.speech.RecognizerIntent
import android.text.format.DateFormat
import android.view.Gravity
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
            val a = h.what
            val row = card.row { reader.readAgain(a) }
            row.line(listOf(a.app, a.chat, a.sender).filter(String::isNotBlank).distinct().joinToString(" · ")).shorten(1)
            row.line(if (a.hidden) "A code" else a.text.ifBlank { "No text" }, muted = false).shorten(3)
            val time = DateFormat.getTimeFormat(this).format(Date(h.time))
            val end = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }
            row.addView(end)
            end.line(time + if (h.why == null) " · Read aloud" else " · Not read, because ${h.why}")
                .layoutParams = LinearLayout.LayoutParams(0, WRAP_CONTENT, 1f)
            if (h.reply != null) end.addView(button("Reply") { reply(reader, a, h.reply) })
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
