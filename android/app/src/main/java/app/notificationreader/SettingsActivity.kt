package app.notificationreader

import android.app.AlertDialog
import android.app.StatusBarManager
import android.app.TimePickerDialog
import android.appwidget.AppWidgetManager
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Intent
import android.graphics.drawable.Icon
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.text.format.DateFormat
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import java.util.Calendar

/** All settings except the apps and chats, on a few pages. */
class SettingsActivity : Page() {
    class About(val title: String, val about: String, val show: SettingsActivity.(LinearLayout) -> Unit)

    private var speaker: Speaker? = null

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        val about = PAGES.firstOrNull { it.title == intent.getStringExtra("page") } ?: return finish()
        about.show(this, page(about.title, back = true))
    }

    private fun whatYouHear(col: LinearLayout) {
        val what = col.card()
        what.flag("Say who is calling", Store.CALLS, true, "Phone calls and calls in apps such as WhatsApp.")
        what.flag("Say only who it is from", Store.NAME_ONLY, false, "Not the message itself.")
        what.flag("Keep it short", Store.SHORT, false, "Long messages are cut. Many messages from one chat become one sentence.")
        what.flag("Leave out emojis", Store.NO_EMOJI, false)
        what.flag("Hide OTPs and codes", Store.OTP, true, "Passwords too. You hear who sent it, but not the code.")
        what.flag(
            "Skip group chats", Store.SKIP_GROUPS, false,
            "Groups with a star, and messages with one of your words, are still read."
        )
        what.flag(
            "Remind me of important messages", Store.REMIND, false,
            "You hear them once more if they are still unread after 5 minutes."
        )

        val words = col.card("Your words")
        words.typed(
            "Words to listen for", "None yet. For example: urgent, or your name", store.words,
            "A message with one of these words is read even in quiet times, and even from a chat you switched off. Put commas between the words.",
            "urgent, your name"
        ) { store.words = it }
        words.typed(
            "Words to skip", "None yet. For example: sale, offer", store.skip,
            "A message with one of these words is not read. Put commas between the words.", "sale, offer"
        ) { store.skip = it }
        words.typed(
            "Say it another way", "", store.say,
            "Short forms in chats, and names. One on each line, such as: brb = be right back", "brb = be right back", lines = 6
        ) { store.say = it }
    }

    /** A row that shows what the user typed, and lets them change it. */
    private fun LinearLayout.typed(
        title: String, none: String, now: String, note: String, hint: String, lines: Int = 1, save: (String) -> Unit
    ) {
        var text = now
        fun shown() = text.lines().filter(String::isNotBlank).joinToString(", ").ifEmpty { none }
        lateinit var second: TextView
        second = row(title, shown()) {
            ask(title, note, text, hint, lines) {
                text = it
                save(it)
                second.text = shown()
            }
        }
        second.shorten(2)
    }

    private fun quietTimes(col: LinearLayout) {
        val quiet = col.card()
        quiet.flag("Only with headphones or Bluetooth", Store.HEADPHONES, false)
        quiet.flag(
            "Obey silent, vibrate and Do Not Disturb", Store.SILENT, true,
            "With headphones on, silent and vibrate do not stop the reading."
        )
        quiet.flag("Stay quiet while I am using the phone", Store.USING, false, "It reads again when the screen is off or locked.")
        quiet.flag("Quiet hours", Store.QUIET, false)
        quiet.beside(timeButton("From", Store.QUIET_START, 22 * 60), timeButton("Until", Store.QUIET_END, 7 * 60))
        col.line(
            "Important chats and messages with one of your words are read even in quiet times. Give a chat its star under Apps and chats."
        ).setPadding(dp(4), dp(12), dp(4), 0)

        col.card("Afterwards").flag(
            "Tell me what I missed", Store.CATCH_UP, false,
            "When you connect headphones or switch off Do Not Disturb. You can also find it all under Recent."
        )
    }

    private fun timeButton(label: String, key: String, default: Int): Button {
        fun text(): String {
            val t = store.number(key, default)
            val c = Calendar.getInstance().apply { set(Calendar.HOUR_OF_DAY, t / 60); set(Calendar.MINUTE, t % 60) }
            return "$label ${DateFormat.getTimeFormat(this).format(c.time)}"
        }
        lateinit var b: Button
        b = button(text()) {
            val t = store.number(key, default)
            TimePickerDialog(this, { _, h, m ->
                store.setNumber(key, h * 60 + m)
                b.text = text()
            }, t / 60, t % 60, DateFormat.is24HourFormat(this)).show()
        }
        return b
    }

    private fun voice(col: LinearLayout) {
        val speaker = Speaker(this).also { speaker = it }
        speaker.onNoVoice = { toast("This phone has no working voice. Install Speech Services by Google from the Play Store.") }
        val voice = col.card()
        voice.slider("Speed", Store.SPEED, 100)
        voice.slider("Volume", Store.VOLUME, 100)
        voice.line("Louder than this? Turn up the media volume of the phone.")
        voice.beside(
            button("Test voice", primary = true) { test(speaker) },
            button("Choose voice") { chooseVoice(speaker) }
        )
        voice.action(button("Phone voice settings") { open(Intent("com.android.settings.TTS_SETTINGS")) })
        col.card("To stop it quickly").flag("Shake the phone to stop talking", Store.SHAKE, false)
    }

    private fun test(speaker: Speaker) =
        speaker.interrupt(Announcement("WhatsApp", "Family", "Ravi", "This is how your messages will sound.", asked = true))

    private fun chooseVoice(speaker: Speaker) {
        val voices = speaker.voices()
        if (voices.isEmpty()) return toast("No other voices were found. Try again in a moment, or add some under Phone voice settings.")
        val count = HashMap<String, Int>()
        val names = listOf("The phone's own choice") + voices.map {
            val language = it.locale.displayName
            "$language ${count.merge(language, 1, Int::plus)}"
        }
        AlertDialog.Builder(this).setTitle("Choose voice")
            .setSingleChoiceItems(names.toTypedArray(), voices.indexOfFirst { it.name == store.voice } + 1) { _, i ->
                store.voice = if (i == 0) "" else voices[i - 1].name
                test(speaker)
            }
            .setPositiveButton("Done", null).show()
    }

    private fun phoneAndLaptop(col: LinearLayout) {
        val both = col.card()
        both.flag(
            "My laptop reads chat apps", Store.LEAVE_CHATS, false,
            "Turn this on while WhatsApp, Telegram and similar apps are read by your laptop, so nothing is read twice."
        )
        both.line("Copy your choices to the laptop app, or bring them from it.")
        both.beside(
            button("Save settings") {
                pick(Intent(Intent.ACTION_CREATE_DOCUMENT).putExtra(Intent.EXTRA_TITLE, "notification-reader-settings.json"), "application/json", SAVE)
            },
            button("Load settings") { pick(Intent(Intent.ACTION_OPEN_DOCUMENT), "*/*", LOAD) }
        )
    }

    @Suppress("DEPRECATION")
    private fun pick(i: Intent, type: String, code: Int) = try {
        startActivityForResult(i.addCategory(Intent.CATEGORY_OPENABLE).setType(type), code)
    } catch (e: ActivityNotFoundException) { toast("This phone has no file picker.") }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(code: Int, result: Int, data: Intent?) {
        val uri = data?.data ?: return
        if (result != RESULT_OK) return
        try {
            if (code == SAVE) {
                contentResolver.openOutputStream(uri, "wt")!!.use { it.write(store.export().toByteArray()) }
                toast("Settings saved. Open this file in the laptop app.")
            } else {
                store.import(contentResolver.openInputStream(uri)!!.use { it.readBytes().toString(Charsets.UTF_8) })
                toast("Settings loaded.")
            }
        } catch (e: Exception) {
            toast(if (code == SAVE) "The file could not be saved." else "This is not a Notification Reader settings file. Nothing was changed.")
        }
    }

    private fun help(col: LinearLayout) {
        val battery = col.card("If it stops by itself")
        battery.line("Some phones close apps to save battery. Find Notification Reader in this list and allow it to run without limits.")
        battery.action(button("Battery settings") { open(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) })

        val buttons = col.card("Buttons outside the app")
        buttons.line("Quick settings, above your notifications: Read now, and Read aloud on or off.")
        if (Build.VERSION.SDK_INT >= 33) buttons.beside(
            button("Add Read now") { addTile(NowTile::class.java, "Read now") },
            button("Add on and off") { addTile(ReadTile::class.java, "Read aloud") }
        ) else buttons.line("Pull down the panel twice, tap the pencil and drag them up.")
        val widgets = AppWidgetManager.getInstance(this)
        if (widgets.isRequestPinAppWidgetSupported) buttons.action(button("Add buttons to the home screen") {
            widgets.requestPinAppWidget(ComponentName(this, Widget::class.java), null, null)
        })

        val version = col.card("New versions")
        version.line("You have version ${packageManager.getPackageInfo(packageName, 0).versionName}.")
        if (resources.getBoolean(R.bool.play)) return
        version.action(button("Look for updates") { open(Intent(Intent.ACTION_VIEW, Uri.parse(RELEASES))) })
        version.line("This opens your browser, because the app itself cannot use the internet.")
    }

    private fun addTile(tile: Class<*>, label: String) {
        if (Build.VERSION.SDK_INT >= 33) getSystemService(StatusBarManager::class.java)
            .requestAddTileService(ComponentName(this, tile), label, Icon.createWithResource(this, R.drawable.ic_tile), mainExecutor) {}
    }

    override fun onDestroy() {
        speaker?.onNoVoice = null
        speaker?.close()
        super.onDestroy()
    }

    companion object {
        private const val SAVE = 1
        private const val LOAD = 2
        private const val RELEASES = "https://github.com/DeepakJaggupalli/notification-reader/releases/latest"

        val PAGES = listOf(
            About("What you hear", "Calls, codes, groups, long messages and your own words") { whatYouHear(it) },
            About("Quiet times", "Headphones, silent, Do Not Disturb and quiet hours") { quietTimes(it) },
            About("Voice", "Choose the voice, its speed and its volume") { voice(it) },
            About("Phone and laptop", "Use the same choices on both, and hear nothing twice") { phoneAndLaptop(it) },
            About("Help and updates", "Battery, buttons outside the app and new versions") { help(it) }
        )
    }
}
