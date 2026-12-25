package app.notificationreader

import android.content.Context
import android.content.pm.ApplicationInfo
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.util.Log
import java.util.Locale

/** Message text is only ever logged in test builds. */
fun Context.testLog(s: String) {
    if (applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE != 0) Log.i("NotifReader", s)
}

/** Speaks announcements one after another with the phone's own voice. Use from the main thread. */
class Speaker(private val ctx: Context) {
    private enum class State { STARTING, READY, FAILED }

    var onNoVoice: (() -> Unit)? = null
    private val main = Handler(Looper.getMainLooper())
    private val store = Store(ctx)
    private val audio = ctx.getSystemService(AudioManager::class.java)
    private val attrs = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_ASSISTANCE_NAVIGATION_GUIDANCE)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
        .setAudioAttributes(attrs).build()
    private val waiting = ArrayList<Announcement>()
    private var state = State.STARTING
    private var pending = 0
    private var count = 0
    private var tts = start()

    private fun start(): TextToSpeech {
        state = State.STARTING
        // The answer arrives later, once the engine is running.
        return TextToSpeech(ctx.applicationContext) { status -> main.post { started(status) } }
    }

    private fun started(status: Int) {
        if (status != TextToSpeech.SUCCESS) {
            state = State.FAILED
            waiting.clear()
            onNoVoice?.invoke()
            return
        }
        tts.setAudioAttributes(attrs)
        tts.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(id: String?) {}
            override fun onDone(id: String?) { ctx.testLog("DONE $id"); main.post { finished() } }
            @Deprecated("Deprecated in Java")
            override fun onError(id: String?) { ctx.testLog("ERROR $id"); main.post { finished() } }
        })
        state = State.READY
        val now = waiting.toList()
        waiting.clear()
        now.forEach { speak(it, false) }
    }

    private fun finished() {
        pending = maxOf(0, pending - 1)
        if (pending == 0) audio.abandonAudioFocusRequest(focus)
    }

    fun say(a: Announcement) {
        if (state == State.FAILED) tts = start()
        if (state == State.READY) speak(a, true) else waiting.add(a)
    }

    private fun canSpeak(tag: String) =
        tts.isLanguageAvailable(Locale.forLanguageTag(tag)) >= TextToSpeech.LANG_AVAILABLE

    private fun speak(a: Announcement, retry: Boolean) {
        val text = Logic.sentence(a, ::canSpeak)
        val tag = Logic.language(text)?.takeIf(::canSpeak)
        if (tag != null) tts.language = Locale.forLanguageTag(tag)
        else if (tts.setLanguage(Locale.getDefault()) < TextToSpeech.LANG_AVAILABLE) tts.language = Locale.US
        tts.setSpeechRate(store.number(Store.SPEED, 100) / 100f)
        audio.requestAudioFocus(focus)
        val ok = tts.speak(text, TextToSpeech.QUEUE_ADD, null, "n${count++}") == TextToSpeech.SUCCESS
        ctx.testLog("SPEAK $text -> $ok")
        if (ok) { pending++; return }
        // The voice engine stopped, for example because it was updated. Start it again once.
        if (retry) { tts.shutdown(); waiting.add(a); tts = start() } else onNoVoice?.invoke()
    }

    fun stop() {
        waiting.clear()
        if (state == State.READY) tts.stop()
        pending = 0
        audio.abandonAudioFocusRequest(focus)
    }

    fun close() { stop(); tts.shutdown() }
}
