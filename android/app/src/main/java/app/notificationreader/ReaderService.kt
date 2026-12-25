package app.notificationreader

import android.app.AlarmManager
import android.app.KeyguardManager
import android.app.Notification
import android.app.PendingIntent
import android.app.RemoteInput
import android.content.Intent
import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import android.text.format.DateFormat
import java.util.Calendar
import java.util.Date

/** Android calls this for every notification. It decides what is new and what may be read aloud. */
class ReaderService : NotificationListenerService() {
    /**
     * Something that came in. why is null when it was read aloud.
     * missed: the user does want to hear this one, but not at that moment.
     */
    class Heard(val time: Long, val what: Announcement, var why: String?, var missed: Boolean, val reply: Notification.Action?)

    /** id is a number made from the message, so that no text has to be kept to know it again. */
    private class Item(val id: Int, val sender: String, val text: String)

    /** isThread: the app sent real messages with senders and times, not just a title and a text. */
    private class Note(
        val app: String, val title: String, val isChat: Boolean, val isThread: Boolean, val isGroup: Boolean, val items: List<Item>
    )

    private val main = Handler(Looper.getMainLooper())
    private lateinit var store: Store
    private lateinit var speaker: Speaker
    private lateinit var calls: Calls
    private val audio by lazy { getSystemService(AudioManager::class.java) }
    private val repeats = Repeats()
    /** What each ordinary notification in the drawer said last, as a number. */
    private val shown = HashMap<String, Int>()
    /** Messages already dealt with. Chat apps send old messages again with every new one. */
    private val done = object : LinkedHashMap<Int, Unit>() {
        override fun removeEldestEntry(eldest: MutableMap.MutableEntry<Int, Unit>) = size > 3000
    }
    /** The latest important message of each notification that is to be read again later. */
    private val reminders = HashMap<String, Announcement>()

    /** What came in lately, the newest first. Only kept in memory, so it is gone when the phone restarts. */
    val recent = ArrayList<Heard>()
    /** What the user can still catch up on, the oldest first. */
    val missed get() = recent.filter { it.missed }.asReversed()
    private var caughtUp = 0L
    private var lastId = 0
    val talking get() = speaker.talking

    override fun onCreate() {
        super.onCreate()
        store = Store(this)
        speaker = Speaker(this)
        calls = Calls(this, speaker)
        speaker.onShake = ::stopSpeaking
        speaker.callRings = { calls.isRinging }
        speaker.onCall = { left -> notHeard(left, "a call started") }
        speaker.onNoVoice = { silent ->
            notHeard(silent, "this phone's voice did not work")
            tell("not read, because this phone's voice did not work. Open Voice below and tap Test voice.")
        }
        audio.registerAudioDeviceCallback(devices, main)
    }

    override fun onDestroy() {
        current = null
        audio.unregisterAudioDeviceCallback(devices)
        main.removeCallbacksAndMessages(null)
        calls.stop()
        speaker.close()
        super.onDestroy()
    }

    override fun onListenerConnected() {
        current = this
        if (store.agreed) begin()
        testLog("CONNECTED")
    }

    /** Whatever is in the drawer already is not new. */
    fun begin() {
        for (sbn in drawer()) parse(sbn)?.let { note -> note.items.forEach { isNew(sbn, note, it) } }
    }

    /** The user took the yes back. */
    fun forget() {
        main.removeCallbacksAndMessages(null)
        stopSpeaking()
        recent.clear()
        reminders.clear()
        shown.clear()
        done.clear()
        repeats.clear()
    }

    override fun onListenerDisconnected() { current = null }

    override fun onNotificationRemoved(sbn: StatusBarNotification) {
        shown.remove(sbn.key)
        reminders.remove(sbn.key)
        calls.over(sbn.key)
    }

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        if (!store.agreed) return
        if (calls.rings(sbn)) return ringing(sbn)
        calls.over(sbn.key)
        // A summary repeats the notifications under it, so it only counts when there are none.
        if (isSummary(sbn)) main.postDelayed({ if (!hasChildren(sbn)) arrived(sbn) }, 1500) else arrived(sbn)
    }

    private fun ringing(sbn: StatusBarNotification) {
        if (!calls.isNew(sbn)) return
        val app = appName(sbn.packageName)
        store.remember(Store.SENDERS, app)
        val why = when {
            !store.flag(Store.CALLS, true) -> "callers are not announced"
            !store.appOn(app) -> "this app is switched off"
            else -> notNow(isCall = true)
        }
        tell(app, why)
        if (why == null) calls.announce(sbn, app) else testLog("SKIP call: $why")
    }

    private fun arrived(sbn: StatusBarNotification) {
        val note = parse(sbn) ?: return
        store.remember(Store.SENDERS, note.app)
        val appOn = store.appOn(note.app)
        if (appOn && (note.isChat || note.items.none { Logic.codeInTitle(note.title, it.text) })) store.remember(Store.SEEN + note.app, note.title)

        for (item in note.items.filter { isNew(sbn, note, it) }) {
            val unwanted = when {
                !appOn -> "this app is switched off"
                store.flag(Store.LEAVE_CHATS, false) && (note.isThread || Logic.isChatApp(note.app)) -> "chat apps are left to your laptop"
                else -> unwanted(note, item)
            }
            val important = store.isImportant(note.app, note.title) || hasMyWord(note, item)
            val why = unwanted ?: notNow(important)
            val what = announcement(note, item).copy(important = important, ids = listOf(++lastId))
            if (appOn) recent.add(0, Heard(System.currentTimeMillis(), what, why, missed = why != null && unwanted == null, reply(sbn)))
            if (recent.size > 50) recent.removeAt(50)
            tell(note.app, why)
            if (why == null) speaker.say(what) else testLog("SKIP $why")
            if (important && unwanted == null && store.flag(Store.REMIND, false)) remindLater(sbn.key, what)
        }
    }

    private fun tell(app: String, why: String?) {
        val time = DateFormat.getTimeFormat(this).format(Date())
        tell("$app, $time: " + if (why == null) "read aloud" else "not read, because $why")
    }

    private fun tell(s: String) {
        store.last = s
        changed?.invoke()
    }

    // ---- what the user asks for

    /** Reads what is in the drawer now. Only the app and chat choices apply. */
    fun readDrawer(): Int {
        stopSpeaking()
        val said = HashSet<String>()
        var count = 0
        for (sbn in drawer().sortedBy { it.postTime }) {
            if (isSummary(sbn) && hasChildren(sbn)) continue
            val note = parse(sbn) ?: continue
            note.items.forEach { isNew(sbn, note, it) }
            if (!store.appOn(note.app)) continue
            for (item in note.items) {
                if (unwanted(note, item) != null) continue
                if (!note.isChat && !said.add("${note.app}|${note.title}|${item.text}")) continue
                again(announcement(note, item))
                count++
            }
        }
        testLog("DRAWER $count")
        changed?.invoke()
        return count
    }

    fun readMissed() {
        stopSpeaking()
        missed.forEach { again(it.what) }
        changed?.invoke()
    }

    /** One message in full, also when only names are read. */
    fun readAgain(what: Announcement) {
        stopSpeaking()
        again(what.copy(nameOnly = false))
        changed?.invoke()
    }

    private fun again(what: Announcement) {
        for (h in heard(what)) { h.missed = false; h.why = null }
        speaker.say(what.copy(asked = true))
    }

    /** Where it stands in the list of what came in. What was read from the drawer has no number, so there the words count. */
    private fun heard(a: Announcement) = recent.filter {
        if (a.ids.isNotEmpty()) it.what.ids.any(a.ids::contains)
        else it.what.app == a.app && it.what.chat == a.chat && it.what.sender == a.sender && it.what.text == a.text
    }

    /** These were cut off or still waited. Under Recent they can be heard later. */
    private fun notHeard(what: List<Announcement>, why: String) {
        val left = what.flatMap(::heard)
        for (h in left) { h.missed = true; h.why = why }
        if (left.isNotEmpty()) testLog("MISSED ${left.size}, because $why")
        changed?.invoke()
    }

    fun stopSpeaking() {
        calls.stop()
        speaker.stop()
    }

    /** The user pauses the reading and may want to hear the rest later. */
    fun pause() {
        calls.stop()
        notHeard(speaker.stop(), "you paused it")
    }

    /** Answers through the notification, the way a watch does. False when the app does not accept it any more. */
    fun answer(action: Notification.Action, text: String): Boolean {
        val answers = Bundle()
        action.remoteInputs.forEach { answers.putCharSequence(it.resultKey, text) }
        val result = Intent().addFlags(Intent.FLAG_RECEIVER_FOREGROUND)
        RemoteInput.addResultsToIntent(action.remoteInputs, result, answers)
        return try {
            action.actionIntent.send(this, 0, result)
            true
        } catch (e: PendingIntent.CanceledException) { false }
    }

    private fun reply(sbn: StatusBarNotification): Notification.Action? {
        val n = sbn.notification
        return (n.actions.orEmpty().toList() + Notification.WearableExtender(n).actions)
            .firstOrNull { a -> a.actionIntent != null && a.remoteInputs.orEmpty().any { it.allowFreeFormInput } }
    }

    // ---- reading later

    private val devices = object : AudioDeviceCallback() {
        private var first = true
        override fun onAudioDevicesAdded(added: Array<AudioDeviceInfo>) {
            // The first time, Android lists what is connected already.
            if (!first && added.any { it.isSink && it.type in HEADPHONE_TYPES }) main.postDelayed({ catchUp() }, 3000)
            first = false
        }
        override fun onAudioDevicesRemoved(removed: Array<AudioDeviceInfo>) {
            if (removed.any { it.isSink && it.type in HEADPHONE_TYPES }) speaker.leaveMusicOff()
        }
    }

    override fun onInterruptionFilterChanged(filter: Int) {
        if (filter == INTERRUPTION_FILTER_ALL) main.postDelayed({ catchUp() }, 1500)
    }

    /** Tells what was missed since the last time: a few messages in full, or how many there are. */
    private fun catchUp() {
        if (!store.flag(Store.CATCH_UP, false) || notNow() != null) return
        val new = missed.filter { it.time > caughtUp }
        caughtUp = System.currentTimeMillis()
        testLog("CATCH UP ${new.size}")
        if (new.size <= 5) new.forEach { again(it.what) }
        else speaker.say(Announcement("Notification Reader", "", "", Logic.missed(new.map { it.what.app }), asked = true))
        changed?.invoke()
    }

    /** Reads an important message once more if it is still in the drawer after a while. */
    private fun remindLater(key: String, what: Announcement) {
        reminders[key] = what
        val time = SystemClock.elapsedRealtime() + if (isTestBuild) 20_000 else 5 * 60_000
        getSystemService(AlarmManager::class.java).setExact(AlarmManager.ELAPSED_REALTIME_WAKEUP, time, "reminder", {
            // A newer message of the same chat brings its own reminder.
            if (current === this && reminders[key] === what) {
                reminders.remove(key)
                val chat = what.chat.takeUnless { it.equals(what.app, ignoreCase = true) }.orEmpty()
                if (store.flag(Store.REMIND, false) && notNow(important = true) == null) speaker.say(what.copy(app = "Reminder, ${what.app}", chat = chat, ids = emptyList()))
            }
        }, main)
    }

    // ---- understanding a notification

    private fun announcement(note: Note, item: Item) = Announcement(
        note.app, note.title, item.sender, item.text,
        nameOnly = store.flag(Store.NAME_ONLY, false),
        hidden = store.flag(Store.OTP, true) && Logic.hidesCode(note.title, item.text, note.isChat),
        isChat = note.isChat
    )

    /** Null for things that are not messages: players, downloads, calls in progress and this app. */
    private fun parse(sbn: StatusBarNotification): Note? {
        val n = sbn.notification
        val x = n.extras
        if (sbn.packageName == packageName && !isTestBuild) return null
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
                Item("${sbn.packageName}|$title|${m.getLong("time")}|$who|$text".hashCode(), who, text)
            }
            val isGroup = x.getBoolean(Notification.EXTRA_IS_GROUP_CONVERSATION, group.isNotBlank())
            return Note(app, title, isChat = true, isThread = true, isGroup = isGroup, items = items)
        }
        val text = (x.getCharSequence(Notification.EXTRA_BIG_TEXT) ?: x.getCharSequence(Notification.EXTRA_TEXT))
            ?.toString().orEmpty()
        if (title.isBlank() && text.isBlank()) return null
        val isChat = n.category == Notification.CATEGORY_MESSAGE || Logic.isChatApp(app)
        return Note(app, title, isChat, isThread = false, isGroup = false, items = listOf(Item(0, "", text)))
    }

    private fun isNew(sbn: StatusBarNotification, note: Note, item: Item): Boolean {
        if (note.isThread) return done.put(item.id, Unit) == null
        val content = ("${note.title}\n${item.text}" + if (note.isChat) "\n${sbn.notification.`when`}" else "").hashCode()
        val before = shown.put(sbn.key, content)
        if (before == content) return false
        if (note.isChat) return true
        if (before != null && sbn.notification.flags and Notification.FLAG_ONLY_ALERT_ONCE != 0) return false
        return !repeats.seen("${note.app}|$content", System.currentTimeMillis())
    }

    // ---- why something is not read, in words for the screen

    private fun about(note: Note, item: Item) = if (note.isChat) item.text else "${note.title} ${item.text}"
    private fun hasMyWord(note: Note, item: Item) = Logic.hasWord(about(note, item), Logic.words(store.words))

    /** The user does not want to hear this one, now or later. */
    private fun unwanted(note: Note, item: Item): String? = when {
        hasMyWord(note, item) -> null
        !store.chatOn(note.app, note.title) -> "this chat is switched off"
        Logic.hasWord(about(note, item), Logic.words(store.skip)) -> "it has a word you skip"
        note.isGroup && store.flag(Store.SKIP_GROUPS, false) && !store.isImportant(note.app, note.title) -> "group chats are skipped"
        else -> null
    }

    /** This is not the moment to speak. Important messages only stop for a pause, a call or missing headphones. */
    private fun notNow(important: Boolean = false, isCall: Boolean = false): String? {
        if (!store.enabled) return "reading is switched off"
        if (store.paused) return "you paused it"
        if (if (isCall) calls.inCall else audio.mode != AudioManager.MODE_NORMAL || calls.isRinging) return "you were in a call"
        val headphones = audio.getDevices(AudioManager.GET_DEVICES_OUTPUTS).any { it.type in HEADPHONE_TYPES }
        if (store.flag(Store.HEADPHONES, false) && !headphones) return "no headphones were connected"
        if (important) return null
        if (store.flag(Store.SILENT, true)) {
            if (currentInterruptionFilter > INTERRUPTION_FILTER_ALL) return "Do Not Disturb was on"
            if (audio.ringerMode != AudioManager.RINGER_MODE_NORMAL && !headphones) return "the phone was on silent or vibrate"
        }
        if (store.flag(Store.USING, false) && getSystemService(PowerManager::class.java).isInteractive &&
            !getSystemService(KeyguardManager::class.java).isKeyguardLocked
        ) return "you were using the phone"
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
        /** Called after something came in or was read. Set by the screen that is open. */
        var changed: (() -> Unit)? = null
        private val HEADPHONE_TYPES = setOf(
            AudioDeviceInfo.TYPE_WIRED_HEADSET, AudioDeviceInfo.TYPE_WIRED_HEADPHONES,
            AudioDeviceInfo.TYPE_USB_HEADSET, AudioDeviceInfo.TYPE_BLUETOOTH_A2DP,
            AudioDeviceInfo.TYPE_HEARING_AID, 26 /* TYPE_BLE_HEADSET, named from Android 12 */
        )
    }
}
