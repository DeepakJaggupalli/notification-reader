package app.notificationreader

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import java.util.Locale

/** Speaks sentences one after another with the phone's own voice. */
class Speaker(private val ctx: Context) {
    private val store = Store(ctx)
    private val audio = ctx.getSystemService(AudioManager::class.java)
    private val attrs = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_ASSISTANT)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
        .setAudioAttributes(attrs).build()
    private val waiting = ArrayList<String>()
    private var ready = false
    private var failed = false
    private var count = 0

    private val tts: TextToSpeech = TextToSpeech(ctx.applicationContext) { status -> onReady(status) }

    private fun onReady(status: Int) {
        // Runs later on the main thread, after the constructor has finished.
        android.os.Handler(ctx.mainLooper).post {
            if (status != TextToSpeech.SUCCESS) { failed = true; waiting.clear(); return@post }
            tts.setAudioAttributes(attrs)
            tts.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
                override fun onStart(id: String?) {}
                override fun onDone(id: String?) = release()
                @Deprecated("Deprecated in Java") override fun onError(id: String?) = release()
                override fun onStop(id: String?, interrupted: Boolean) = release()
            })
            ready = true
            waiting.forEach { say(it) }
            waiting.clear()
        }
    }

    private fun release() { if (!tts.isSpeaking) audio.abandonAudioFocusRequest(focus) }

    /** Returns false when the phone has no working voice. */
    fun say(text: String): Boolean {
        if (failed) return false
        if (!ready) { waiting.add(text); return true }
        val wanted = Logic.language(text)?.let { Locale.forLanguageTag(it) }
        val usable = wanted != null && tts.isLanguageAvailable(wanted) >= TextToSpeech.LANG_AVAILABLE
        tts.language = if (usable) wanted else Locale.getDefault()
        tts.setSpeechRate(store.number(Store.SPEED, 100) / 100f)
        audio.requestAudioFocus(focus)
        return tts.speak(text, TextToSpeech.QUEUE_ADD, null, "n${count++}") == TextToSpeech.SUCCESS
    }

    fun stop() { waiting.clear(); if (ready) tts.stop() }
    fun close() { stop(); tts.shutdown(); audio.abandonAudioFocusRequest(focus) }
}
