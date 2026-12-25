package app.notificationreader

import android.content.ComponentName
import android.content.Context
import android.content.pm.ApplicationInfo
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.speech.tts.Voice
import android.util.Log
import java.util.Locale

val Context.isTestBuild get() = applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE != 0

/** Message text is only ever logged in test builds. */
fun Context.testLog(s: String) {
    if (isTestBuild) Log.i("NotifReader", s)
}

/** Speaks announcements one after another with the phone's own voice. Use from the main thread. */
class Speaker(private val ctx: Context) {
    private enum class State { STARTING, READY, FAILED }

    /** Called with what the phone could not say. */
    var onNoVoice: ((List<Announcement>) -> Unit)? = null
    /** Called with what was not said to its end, because a call started. */
    var onCall: ((List<Announcement>) -> Unit)? = null
    /** Called when the phone is shaken while it speaks. */
    var onShake: () -> Unit = { stop() }
    /** True while a call rings, also in an app such as WhatsApp. Android itself does not always tell. */
    var callRings: () -> Boolean = { false }
    private val main = Handler(Looper.getMainLooper())
    private val store = Store(ctx)
    private val audio = ctx.getSystemService(AudioManager::class.java)
    private val attrs = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_ASSISTANCE_NAVIGATION_GUIDANCE)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build()
    private val focus = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK)
        .setAudioAttributes(attrs)
        .setOnAudioFocusChangeListener({ change ->
            // Another app took the sound. Only a call stops the reading, and it can take a moment to show.
            if (change < 0) for (ms in longArrayOf(100, 600, 2000)) main.postDelayed(::stopInCall, ms)
        }, main).build()

    /** From Android 12 on, the phone tells when a call starts. Before that, only the loss of the sound shows it. */
    private val modes: Any? = if (Build.VERSION.SDK_INT < 31) null else
        AudioManager.OnModeChangedListener { stopInCall() }.also { audio.addOnModeChangedListener(ctx.mainExecutor, it) }

    /** Music that was stopped for the voice, and what lets it go on afterwards. */
    private var stopped = emptyList<MediaController>()
    private val goOn = Runnable { musicGoesOn() }

    /** Keeps the phone from falling asleep between two sentences. */
    private val awake = ctx.getSystemService(PowerManager::class.java)
        .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "NotificationReader:speaking").apply { setReferenceCounted(false) }

    private val queue = ArrayList<Announcement>()
    /** What is spoken now, and the number the voice engine knows it by. */
    private var now: Announcement? = null
    private var number = 0
    private var foreign = false
    private val tooLong = Runnable { giveUp() }
    /** What was spoken last, and when that ended. */
    private var before: Announcement? = null
    private var ended = 0L
    val talking get() = now != null

    private val sensors = ctx.getSystemService(SensorManager::class.java)
    private val shake = Shake()
    private val moves = object : SensorEventListener {
        override fun onSensorChanged(e: SensorEvent) {
            if (!shake.moved(e.values[0], e.values[1], e.values[2], SystemClock.elapsedRealtime())) return
            ctx.testLog("STOPPED by shaking")
            onShake()
        }
        override fun onAccuracyChanged(s: Sensor?, accuracy: Int) {}
    }

    private var voice: Voice? = null
    private var restarted = false
    private var state = State.STARTING
    private var tts = start()

    private fun start(): TextToSpeech {
        state = State.STARTING
        // The answer arrives later, once the engine is running.
        return TextToSpeech(ctx.applicationContext) { status -> main.post { started(status) } }
    }

    private fun restart() {
        tts.shutdown()
        tts = start()
    }

    private fun started(status: Int) {
        if (status != TextToSpeech.SUCCESS) {
            state = State.FAILED
            val waiting = queue.toList()
            stop()
            if (waiting.isNotEmpty()) onNoVoice?.invoke(waiting)
            return
        }
        tts.setAudioAttributes(attrs)
        tts.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
            override fun onStart(id: String?) {}
            override fun onDone(id: String?) { ctx.testLog("DONE $id"); main.post { finished(id, true) } }
            @Deprecated("Deprecated in Java")
            override fun onError(id: String?) { ctx.testLog("ERROR $id"); main.post { finished(id, false) } }
        })
        state = State.READY
        next()
    }

    fun say(a: Announcement) {
        awake.acquire(60_000)
        val place = if (a.important) queue.indexOfFirst { !it.important } else -1
        queue.add(if (place < 0) queue.size else place, a)
        next()
    }

    /** Says this at once, instead of everything that is waiting. */
    fun interrupt(a: Announcement) {
        val left = stop()
        if (a.isCall) cut(left)
        say(a)
    }

    private fun cut(left: List<Announcement>) {
        val messages = left.filterNot { it.isCall }
        if (messages.isNotEmpty()) onCall?.invoke(messages)
    }

    private fun next() {
        if (now != null) return
        if (queue.isEmpty()) return rest()
        when (state) {
            State.STARTING -> {}
            State.FAILED -> restart()
            State.READY -> speak(Logic.next(queue, store.flag(Store.SHORT, false)))
        }
    }

    /** otherVoices = false: only the phone's default voice, after the voice of another language failed. */
    private fun speak(a: Announcement, otherVoices: Boolean = true) {
        fun canSpeak(tag: String) =
            otherVoices && tts.isLanguageAvailable(Locale.forLanguageTag(tag)) >= TextToSpeech.LANG_AVAILABLE
        val silence = SystemClock.elapsedRealtime() - ended
        val style = SpeechStyle(store.flag(Store.SHORT, false), !store.flag(Store.NO_EMOJI, false), Logic.sayAs(store.say))
        val text = Logic.sentence(a, before.takeIf { silence < 10_000 }, style, ::canSpeak)
        val tag = Logic.language(text)?.takeIf(::canSpeak)
        val speed = store.number(Store.SPEED, 100)
        val volume = Bundle().apply { putFloat(TextToSpeech.Engine.KEY_PARAM_VOLUME, store.number(Store.VOLUME, 100) / 100f) }
        useVoice(tag)
        tts.setSpeechRate(speed / 100f)
        quietMusic()
        number++
        // The notification makes its own sound first. Without this pause it would cover the first words.
        val pause = silence > 1000 && !a.asked && !a.isCall
        if (pause) tts.playSilentUtterance(900, TextToSpeech.QUEUE_FLUSH, null)
        val queueing = if (pause) TextToSpeech.QUEUE_ADD else TextToSpeech.QUEUE_FLUSH
        val ok = tts.speak(text, queueing, volume, "n$number") == TextToSpeech.SUCCESS
        ctx.testLog("SPEAK $text -> $ok")
        if (ok) {
            now = a
            foreign = tag != null
            restarted = false
            listenForShaking(true)
            val limit = 20_000L + text.length * 30_000L / speed
            awake.acquire(limit + 5000)
            main.postDelayed(tooLong, limit)
        } else if (!restarted) {
            // The voice engine stopped, for example because it was updated. Start it again once.
            restarted = true
            queue.add(0, a)
            restart()
        } else {
            restarted = false
            onNoVoice?.invoke(listOf(a))
            next()
        }
    }

    /** Makes music quieter while the phone speaks. Android 15 refuses that to an app that is not on the screen. Then the music stops for that time. */
    private fun quietMusic() {
        main.removeCallbacks(goOn)
        val given = audio.requestAudioFocus(focus) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
        ctx.testLog("FOCUS $given")
        if (given) return
        val loud = playing()
        loud.forEach { it.transportControls.pause() }
        // When the user started something else meanwhile, the music from before stays off.
        if (loud.any(::isNew)) stopped = loud
    }

    /** True for a player that this app did not stop. */
    private fun isNew(p: MediaController) = stopped.none { it.sessionToken == p.sessionToken }

    /** The players that play on this phone now. */
    private fun playing(): List<MediaController> = try {
        ctx.getSystemService(MediaSessionManager::class.java).getActiveSessions(ComponentName(ctx, ReaderService::class.java)).filter {
            val state = it.playbackState?.state
            (state == PlaybackState.STATE_PLAYING || state == PlaybackState.STATE_BUFFERING) &&
                it.playbackInfo?.playbackType == MediaController.PlaybackInfo.PLAYBACK_TYPE_LOCAL
        }
    } catch (e: SecurityException) { emptyList() } // the access to notifications was taken back

    private fun useVoice(tag: String?) {
        if (tag != null) {
            tts.language = Locale.forLanguageTag(tag)
            return
        }
        val chosen = store.voice
        if (chosen.isNotEmpty()) {
            if (voice?.name != chosen) voice = voices().firstOrNull { it.name == chosen }
            if (voice != null && tts.setVoice(voice) == TextToSpeech.SUCCESS) return
        }
        if (tts.setLanguage(Locale.getDefault()) < TextToSpeech.LANG_AVAILABLE) tts.language = Locale.US
    }

    /** The voices of the phone's own language that work without internet, the phone's own country first. */
    fun voices(): List<Voice> {
        val own = Locale.getDefault()
        val all = try { tts.voices } catch (e: Exception) { null } // some engines cannot answer this
        return all.orEmpty().filter {
            it.locale.language == own.language && !it.isNetworkConnectionRequired &&
                TextToSpeech.Engine.KEY_FEATURE_NOT_INSTALLED !in it.features.orEmpty()
        }.sortedWith(compareBy({ it.locale.country != own.country }, { it.locale.country }, { it.name }))
    }

    /** The engine is done with this one. Answers about something older do not count. */
    private fun finished(id: String?, ok: Boolean) {
        val a = now ?: return
        if (id != "n$number") return
        now = null
        main.removeCallbacks(tooLong)
        // Often a voice that is not downloaded yet. Then at least say who wrote, with the default voice.
        if (!ok && foreign) return speak(a, otherVoices = false)
        if (!ok) onNoVoice?.invoke(listOf(a))
        before = a
        ended = SystemClock.elapsedRealtime()
        next()
    }

    /** The engine did not answer for far too long. The next message must not wait for ever. */
    private fun giveUp() {
        tts.stop()
        finished("n$number", true)
    }

    private fun stopInCall() {
        val a = now ?: return
        // The name of a caller is said while it rings. The reader service stops that.
        if (a.isCall || audio.mode == AudioManager.MODE_NORMAL) return
        ctx.testLog("STOPPED by a call")
        cut(stop())
    }

    /** Stops everything. The answer is what was not said to its end. */
    fun stop(): List<Announcement> {
        val left = listOfNotNull(now) + queue
        queue.clear()
        now = null
        before = null
        number++
        main.removeCallbacks(tooLong)
        if (state == State.READY) tts.stop()
        rest()
        return left
    }

    /** Nothing more to say: gives the sound back to the music and lets the phone sleep. */
    private fun rest() {
        audio.abandonAudioFocusRequest(focus)
        listenForShaking(false)
        if (stopped.isEmpty()) return awake.release()
        // Not at once, because something else may be said right away. The phone must not fall asleep before that.
        main.removeCallbacks(goOn)
        main.postDelayed(goOn, 1000)
        awake.acquire(3000)
    }

    /** Waits for the end of a call. The music stays off when the user closed the player or started something else meanwhile. */
    private fun musicGoesOn() {
        if (audio.mode != AudioManager.MODE_NORMAL || callRings()) {
            main.postDelayed(goOn, 2000)
            return
        }
        if (playing().none(::isNew)) stopped.filter { (it.playbackState?.state ?: 0) > PlaybackState.STATE_STOPPED }.forEach { it.transportControls.play() }
        stopped = emptyList()
    }

    /** The headphones are gone. The music must not go on from the loudspeaker. */
    fun leaveMusicOff() { stopped = emptyList() }

    private fun listenForShaking(on: Boolean) {
        sensors.unregisterListener(moves)
        if (!on || !store.flag(Store.SHAKE, false)) return
        sensors.registerListener(moves, sensors.getDefaultSensor(Sensor.TYPE_ACCELEROMETER) ?: return, SensorManager.SENSOR_DELAY_GAME, main)
    }

    fun close() {
        stop()
        main.removeCallbacks(goOn)
        callRings = { false }
        if (audio.mode == AudioManager.MODE_NORMAL) musicGoesOn()
        if (Build.VERSION.SDK_INT >= 31) audio.removeOnModeChangedListener(modes as AudioManager.OnModeChangedListener)
        tts.shutdown()
    }
}
