package app.notificationreader

import android.app.Notification
import android.app.Person
import android.content.Context
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.service.notification.StatusBarNotification
import android.telecom.TelecomManager

/** Says who is calling while the phone rings, for phone calls and for calls in apps such as WhatsApp. */
class Calls(private val ctx: Context, private val speaker: Speaker) {
    private val main = Handler(Looper.getMainLooper())
    private val audio = ctx.getSystemService(AudioManager::class.java)
    /** The notification of the call that rings now. */
    private var ringing: String? = null
    private var since = 0L
    private var announcing = false

    /** True from the first sign of a call. Android itself says so a moment later. No call rings for more than a minute. */
    val isRinging get() = ringing != null && SystemClock.elapsedRealtime() - since < 60_000
    val inCall get() = audio.mode == AudioManager.MODE_IN_CALL || audio.mode == AudioManager.MODE_IN_COMMUNICATION

    private fun isDialer(pkg: String) = pkg.contains("dialer") || pkg.contains("incallui") ||
        pkg == ctx.getSystemService(TelecomManager::class.java)?.defaultDialerPackage

    /** True for a call that is not answered yet. */
    fun rings(sbn: StatusBarNotification): Boolean {
        val n = sbn.notification
        return when (n.extras.getInt("android.callType")) { // Android 12 and later: 1 rings, 2 is a call in progress
            0 -> n.category == Notification.CATEGORY_CALL && n.fullScreenIntent != null ||
                audio.mode == AudioManager.MODE_RINGTONE && n.flags and Notification.FLAG_ONGOING_EVENT != 0 && isDialer(sbn.packageName)
            1 -> true
            else -> false
        }
    }

    /** True the first time a call is seen. Its notification is often posted again while it rings. */
    fun isNew(sbn: StatusBarNotification): Boolean {
        if (sbn.key == ringing) return false
        ringing = sbn.key
        since = SystemClock.elapsedRealtime()
        return true
    }

    fun announce(sbn: StatusBarNotification, app: String) {
        val x = sbn.notification.extras
        fun line(key: String) = x.getCharSequence(key)?.toString().orEmpty()
        @Suppress("DEPRECATION")
        val person = x.getParcelable<Person>("android.callPerson")?.name?.toString()
        val who = person?.ifBlank { null } ?: Logic.caller(line(Notification.EXTRA_TITLE), line(Notification.EXTRA_TEXT))
        announcing = true
        ring(sbn.key, Announcement(if (isDialer(sbn.packageName)) "" else app, "", who, "", isCall = true), 0)
    }

    /** Runs four times a second until the call is answered or over. The name is said now, after 6 and after 12 seconds. */
    private fun ring(key: String, call: Announcement, step: Int) {
        if (key != ringing || !announcing) return
        if (inCall) return stop()
        if (step % 24 == 0) speaker.interrupt(call)
        if (step < 71) main.postDelayed({ ring(key, call, step + 1) }, 250) else announcing = false
    }

    /** This notification is gone, or is no longer a call that rings. */
    fun over(key: String) {
        if (key != ringing) return
        ringing = null
        stop()
    }

    fun stop() {
        if (!announcing) return
        announcing = false
        speaker.stop()
    }
}
