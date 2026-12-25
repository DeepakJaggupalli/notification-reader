package app.notificationreader

import android.app.Notification
import android.content.pm.ApplicationInfo
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import android.text.format.DateFormat
import java.util.Calendar
import java.util.Date

/** Android calls this for every notification. It decides what is new and what may be read aloud. */
class ReaderService : NotificationListenerService() {
    private class Item(val id: String, val sender: String, val text: String)

    /** isThread: the app sent real messages with senders and times, not just a title and a text. */
    private class Note(val app: String, val title: String, val isChat: Boolean, val isThread: Boolean, val items: List<Item>)

    private val main = Handler(Looper.getMainLooper())
    private lateinit var store: Store
    private lateinit var speaker: Speaker
    private val repeats = Repeats()
    /** What each ordinary notification in the drawer said last. */
    private val shown = HashMap<String, String>()
    /** Messages already dealt with. Chat apps send old messages again with every new one. */
    private val done = object : LinkedHashMap<String, Unit>() {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<String, Unit>) = size > 3000
    }

    override fun onCreate() {
        super.onCreate()
        store = Store(this)
        speaker = Speaker(this)
        speaker.onNoVoice = { store.last = "not read, because this phone's voice did not work. Tap Test voice to check it." }
    }

    override fun onDestroy() {
        current = null
        main.removeCallbacksAndMessages(null)
        speaker.close()
        super.onDestroy()
    }

    override fun onListenerConnected() {
        current = this
        // Whatever is in the drawer already is not new.
        for (sbn in drawer()) parse(sbn)?.let { note -> note.items.forEach { isNew(sbn, note, it) } }
        testLog("CONNECTED")
    }

    override fun onListenerDisconnected() { current = null }

    override fun onNotificationRemoved(sbn: StatusBarNotification) { shown.remove(sbn.key) }

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        // A summary repeats the notifications under it, so it only counts when there are none.
        if (isSummary(sbn)) main.postDelayed({ if (!hasChildren(sbn)) arrived(sbn) }, 1500) else arrived(sbn)
    }

    private fun arrived(sbn: StatusBarNotification) {
        val note = parse(sbn) ?: return
        store.remember(Store.SENDERS, note.app)
        val appOn = store.appOn(note.app)
        if (appOn && !Logic.hidesCode(note.title, "", note.isChat)) store.remember(Store.SEEN + note.app, note.title)

        val fresh = note.items.filter { isNew(sbn, note, it) }
        if (fresh.isEmpty()) return
        val why = if (!appOn) "this app is switched off" else quietReason(note)
        val time = DateFormat.getTimeFormat(this).format(Date())
        store.last = "${note.app}, $time: " + if (why == null) "read aloud" else "not read, because $why"
        if (why != null) testLog("SKIP $why") else fresh.forEach { speak(note, it) }
    }

    /** Reads what is in the drawer now. The user asked, so only their app and chat choices apply. */
    fun readDrawer(): Int {
        speaker.stop()
        val said = HashSet<String>()
        var count = 0
        for (sbn in drawer().sortedBy { it.postTime }) {
            if (isSummary(sbn) && hasChildren(sbn)) continue
            val note = parse(sbn) ?: continue
            note.items.forEach { isNew(sbn, note, it) }
            if (!store.appOn(note.app) || !store.chatOn(note.app, note.title)) continue
            for (item in note.items) {
                if (!note.isChat && !said.add("${note.app}|${note.title}|${item.text}")) continue
                speak(note, item)
                count++
            }
        }
        testLog("DRAWER $count")
        return count
    }

    fun stopSpeaking() = speaker.stop()

    private fun speak(note: Note, item: Item) = speaker.say(
        Announcement(
            note.app, note.title, item.sender, item.text,
            nameOnly = store.flag(Store.NAME_ONLY, false),
            hidden = store.flag(Store.OTP, true) && Logic.hidesCode(note.title, item.text, note.isChat)
        )
    )

    /** Null for things that are not messages: players, downloads, calls in progress and this app. */
    private fun parse(sbn: StatusBarNotification): Note? {
        val n = sbn.notification
        val x = n.extras
        if (sbn.packageName == packageName && applicationInfo.flags and ApplicationInfo.FLAG_DEBUGGABLE == 0) return null
        if (n.flags and (Notification.FLAG_ONGOING_EVENT or Notification.FLAG_FOREGROUND_SERVICE) != 0) return null
        if (n.category == Notification.CATEGORY_TRANSPORT || n.category == Notification.CATEGORY_PROGRESS) return null
        if (x.getInt(Notification.EXTRA_PROGRESS_MAX) > 0) return null

        val app = appName(sbn.packageName)
        val heading = x.getCharSequence(Notification.EXTRA_TITLE)?.toString().orEmpty()
        val group = x.getCharSequence(Notification.EXTRA_CONVERSATION_TITLE)?.toString().orEmpty()
        val title = Logic.chatName(group.ifBlank { heading })
        @Suppress("DEPRECATION")
        val messages = x.getParcelableArray(Notification.EXTRA_MESSAGES)?.filterIsInstance<Bundle>()
        if (!messages.isNullOrEmpty()) {
            // A message without a sender is the user's own reply.
            val items = messages.mapNotNull { m ->
                val who = m.getCharSequence("sender")?.toString() ?: return@mapNotNull null
                val text = m.getCharSequence("text")?.toString().orEmpty()
                Item("${sbn.packageName}|$title|${m.getLong("time")}|$who|$text", who, text)
            }
            return Note(app, title, isChat = true, isThread = true, items = items)
        }
        val text = (x.getCharSequence(Notification.EXTRA_BIG_TEXT) ?: x.getCharSequence(Notification.EXTRA_TEXT))
            ?.toString().orEmpty()
        if (title.isBlank() && text.isBlank()) return null
        val isChat = n.category == Notification.CATEGORY_MESSAGE || Logic.isChatApp(app)
        return Note(app, title, isChat, isThread = false, items = listOf(Item("", "", text)))
    }

    private fun isNew(sbn: StatusBarNotification, note: Note, item: Item): Boolean {
        if (note.isThread) return done.put(item.id, Unit) == null
        val content = "${note.title}\n${item.text}" + if (note.isChat) "\n${sbn.notification.`when`}" else ""
        val before = shown.put(sbn.key, content)
        if (before == content) return false
        if (note.isChat) return true
        if (before != null && sbn.notification.flags and Notification.FLAG_ONLY_ALERT_ONCE != 0) return false
        return !repeats.seen("${note.app}|$content", System.currentTimeMillis())
    }

    /** Why this may not be read aloud now, in words for the main screen. Null means it may. */
    private fun quietReason(note: Note): String? {
        if (!store.enabled) return "reading is switched off"
        if (!store.chatOn(note.app, note.title)) return "this chat is switched off"
        if (store.flag(Store.LEAVE_CHATS, false) && (note.isThread || Logic.isChatApp(note.app)))
            return "chat apps are left to your laptop"
        val audio = getSystemService(AudioManager::class.java)
        if (audio.mode != AudioManager.MODE_NORMAL) return "you were in a call"
        val headphones = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in HEADPHONE_TYPES }
        if (store.flag(Store.SILENT, true)) {
            if (currentInterruptionFilter > INTERRUPTION_FILTER_ALL) return "Do Not Disturb was on"
            if (audio.ringerMode != AudioManager.RINGER_MODE_NORMAL && !headphones) return "the phone was on silent or vibrate"
        }
        if (store.flag(Store.HEADPHONES, false) && !headphones) return "no headphones were connected"
        if (store.flag(Store.QUIET, false)) {
            val c = Calendar.getInstance()
            val now = c.get(Calendar.HOUR_OF_DAY) * 60 + c.get(Calendar.MINUTE)
            if (Logic.inQuietHours(now, store.number(Store.QUIET_START, 22 * 60), store.number(Store.QUIET_END, 7 * 60)))
                return "it was quiet hours"
        }
        return null
    }

    private fun isSummary(sbn: StatusBarNotification) = sbn.notification.flags and Notification.FLAG_GROUP_SUMMARY != 0
    private fun hasChildren(sbn: StatusBarNotification) = drawer().any { it.groupKey == sbn.groupKey && it.key != sbn.key }
    private fun drawer(): List<StatusBarNotification> =
        try { activeNotifications?.toList().orEmpty() } catch (e: RuntimeException) { emptyList() }

    private fun appName(pkg: String): String = try {
        packageManager.getApplicationLabel(packageManager.getApplicationInfo(pkg, 0)).toString().trim()
    } catch (e: Exception) { pkg }

    companion object {
        /** The running reader, or null while Android has not connected it. */
        var current: ReaderService? = null
            private set
        private val HEADPHONE_TYPES = setOf(
            AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
            AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
            AudioDeviceInfo.TYPE_HEARING_AID, 26 /* TYPE_BLE_HEADSET, named from Android 12 */
        )
    }
}
