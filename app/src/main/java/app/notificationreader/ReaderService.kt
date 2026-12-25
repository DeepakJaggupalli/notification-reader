package app.notificationreader

import android.app.Notification
import android.content.pm.ApplicationInfo
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Bundle
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import android.util.Log
import java.util.Calendar

class ReaderService : NotificationListenerService() {
    private class Item(val sender: String, val text: String)

    private lateinit var store: Store
    private lateinit var speaker: Speaker
    private var connectedAt = 0L
    /** Newest message time already handled, per notification. */
    private val lastTime = HashMap<String, Long>()
    /** Last text handled, per ordinary notification. */
    private val lastText = HashMap<String, String>()

    override fun onCreate() {
        super.onCreate()
        store = Store(this)
        speaker = Speaker(this)
        current = this
    }

    override fun onDestroy() {
        current = null
        speaker.close()
        super.onDestroy()
    }

    override fun onListenerConnected() { connectedAt = System.currentTimeMillis() }

    fun stopSpeaking() = speaker.stop()

    override fun onNotificationPosted(sbn: StatusBarNotification) { handle(sbn, false) }

    /** Reads what is in the drawer now. The user asked, so quiet rules do not apply. */
    fun readDrawer(): Int {
        speaker.stop()
        val now = try { activeNotifications } catch (e: RuntimeException) { null }
        return now.orEmpty().sortedBy { it.postTime }.sumOf { handle(it, true) }
    }

    /** Returns how many sentences were spoken. */
    private fun handle(sbn: StatusBarNotification, asked: Boolean): Int {
        val pkg = sbn.packageName
        if (pkg == packageName || !store.appOn(pkg)) return 0
        val n = sbn.notification
        val skip = Notification.FLAG_GROUP_SUMMARY or Notification.FLAG_ONGOING_EVENT or
            Notification.FLAG_FOREGROUND_SERVICE
        if (n.flags and skip != 0) return 0
        if (n.category == Notification.CATEGORY_TRANSPORT || n.category == Notification.CATEGORY_PROGRESS) return 0

        val x = n.extras
        val title = x.getCharSequence(Notification.EXTRA_TITLE)?.toString().orEmpty()
        val group = x.getCharSequence(Notification.EXTRA_CONVERSATION_TITLE)?.toString().orEmpty()
        val chat = Logic.chatName(group.ifBlank { title })
        if (chat.isNotEmpty() && store.set("seen:$pkg").size < 300) store.toggle("seen:$pkg", chat, true)

        // Always work out what is new, so a skipped message is not read later.
        val items = newItems(sbn, title, asked)
        if (items.isEmpty()) return 0
        val reason = blockedBy(pkg, chat, asked)
        if (reason != null) { log("SKIP $reason"); return 0 }

        val app = appName(pkg)
        var spoken = 0
        for (item in items) {
            if (store.flag(Store.OTP, true) && Logic.looksLikeOtp(item.text)) { log("SKIP otp"); continue }
            val s = Logic.sentence(app, chat, item.sender, item.text, store.flag(Store.NAME_ONLY, false))
            val ok = speaker.say(s)
            if (ok) spoken++
            log("${if (asked) "DRAWER" else "SPEAK"} $s -> $ok")
        }
        return spoken
    }

    private fun newItems(sbn: StatusBarNotification, title: String, all: Boolean): List<Item> {
        val x = sbn.notification.extras
        @Suppress("DEPRECATION")
        val messages = x.getParcelableArray(Notification.EXTRA_MESSAGES)?.filterIsInstance<Bundle>()
        if (!messages.isNullOrEmpty()) {
            val since = lastTime[sbn.key] ?: connectedAt
            val fresh = messages.filter { all || it.getLong("time") > since }
            lastTime[sbn.key] = maxOf(since, messages.maxOf { it.getLong("time") })
            // A message without a sender is the user's own reply.
            return fresh.mapNotNull { m ->
                val who = m.getCharSequence("sender")?.toString() ?: return@mapNotNull null
                Item(who, m.getCharSequence("text")?.toString().orEmpty())
            }
        }
        val text = (x.getCharSequence(Notification.EXTRA_BIG_TEXT) ?: x.getCharSequence(Notification.EXTRA_TEXT))
            ?.toString().orEmpty()
        if (title.isBlank() && text.isBlank()) return emptyList()
        if (!all && sbn.postTime < connectedAt) return emptyList()
        if (lastText.put(sbn.key, "$title\n$text") == "$title\n$text" && !all) return emptyList()
        return listOf(Item("", text))
    }

    override fun onNotificationRemoved(sbn: StatusBarNotification) {
        lastText.remove(sbn.key)
        // lastTime stays: messaging apps re-post old messages after a chat is opened.
    }

    private fun blockedBy(pkg: String, chat: String, asked: Boolean): String? {
        if (!store.chatOn(pkg, chat)) return "chat-off"
        if (asked) return null
        if (!store.enabled) return "off"
        val audio = getSystemService(AudioManager::class.java)
        if (audio.mode != AudioManager.MODE_NORMAL) return "call"
        if (store.flag(Store.SILENT, true) && audio.ringerMode == AudioManager.RINGER_MODE_SILENT) return "silent"
        if (store.flag(Store.HEADPHONES, false) && !headphones(audio)) return "no-headphones"
        if (store.flag(Store.QUIET, false)) {
            val c = Calendar.getInstance()
            val now = c.get(Calendar.HOUR_OF_DAY) * 60 + c.get(Calendar.MINUTE)
            if (Logic.inQuietHours(now, store.number(Store.QUIET_START, 22 * 60), store.number(Store.QUIET_END, 7 * 60)))
                return "quiet-hours"
        }
        return null
    }

    private fun headphones(audio: AudioManager) =
        audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in HEADPHONE_TYPES }

    private fun appName(pkg: String): String = try {
        packageManager.getApplicationLabel(packageManager.getApplicationInfo(pkg, 0)).toString()
    } catch (e: Exception) { "" }

    /** Message text is only ever logged in test builds. */
    private fun log(s: String) {
        if (applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE != 0) Log.i("NotifReader", s)
    }

    companion object {
        var current: ReaderService? = null
        private val HEADPHONE_TYPES = setOf(
            AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
            AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
            AudioDeviceInfo.TYPE_HEARING_AID, 26 /* TYPE_BLE_HEADSET */
        )
    }
}
