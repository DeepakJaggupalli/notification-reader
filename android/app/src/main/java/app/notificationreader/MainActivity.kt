package app.notificationreader

import android.app.NotificationManager
import android.app.TimePickerDialog
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Intent
import android.media.AudioManager
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.service.notification.NotificationListenerService
import android.text.format.DateFormat
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.SeekBar
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import java.util.Calendar

class MainActivity : Page() {
    private lateinit var speaker: Speaker
    private lateinit var enabled: Switch
    private lateinit var status: TextView
    private lateinit var last: TextView
    private lateinit var setup: List<View>
    private lateinit var ready: LinearLayout
    private val listener by lazy { ComponentName(this, ReaderService::class.java) }

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        speaker = Speaker(this)
        speaker.onNoVoice = { toast("This phone has no working voice. Install Speech Services by Google from the Play Store.") }
        val col = page("Notification Reader", back = false)

        val top = col.card()
        enabled = top.toggle("Read notifications aloud", store.enabled) {
            store.setFlag(Store.ENABLED, it)
            if (!it) ReaderService.current?.stopSpeaking()
            refresh()
        }
        status = top.line("")
        last = top.line("")
        setup = listOf(
            top.action(button("Allow notification access", primary = true) {
                open(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))
            }),
            top.line("Does Android say this is a restricted setting? Open App info, tap the three dots at the top, choose Allow restricted settings, then come back and try again."),
            top.action(button("Open App info") {
                open(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
            })
        )
        ready = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        ready.pair(
            button("Read my notifications now", primary = true) {
                when (ReaderService.current?.readDrawer()) {
                    null -> toast("Android is still starting the reader. Try again in a moment.")
                    0 -> toast("Nothing to read right now.")
                }
            },
            button("Stop talking") { speaker.stop(); ReaderService.current?.stopSpeaking() }
        )
        top.addView(ready)
        top.action(button("Choose apps and chats") { startActivity(Intent(this, AppsActivity::class.java)) })

        val privacy = col.card("Privacy")
        privacy.flag("Hide OTPs and codes", Store.OTP, true, "You hear who sent it, but not the code.")
        privacy.flag("Only with headphones or Bluetooth", Store.HEADPHONES, false)
        privacy.flag("Say only who it is from", Store.NAME_ONLY, false)

        val quiet = col.card("Quiet times")
        quiet.flag(
            "Obey silent, vibrate and Do Not Disturb", Store.SILENT, true,
            "With headphones on, silent and vibrate do not stop the reading."
        )
        quiet.flag("Quiet hours", Store.QUIET, false)
        quiet.pair(timeButton("From", Store.QUIET_START, 22 * 60), timeButton("Until", Store.QUIET_END, 7 * 60))

        val voice = col.card("Voice")
        val speed = voice.line("")
        fun showSpeed(v: Int) { speed.text = "Speed: $v%" }
        showSpeed(store.number(Store.SPEED, 100))
        voice.addView(SeekBar(this).apply {
            max = 150
            progress = store.number(Store.SPEED, 100) - 50
            contentDescription = "Speech speed"
            minimumHeight = dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: SeekBar, v: Int, user: Boolean) {
                    showSpeed(v + 50)
                    store.setNumber(Store.SPEED, v + 50)
                }
                override fun onStartTrackingTouch(s: SeekBar) {}
                override fun onStopTrackingTouch(s: SeekBar) {}
            })
        })
        voice.pair(
            button("Test voice") {
                speaker.say(Announcement("WhatsApp", "Family", "Ravi", "This is how your messages will sound."))
            },
            button("Phone voice settings") { open(Intent("com.android.settings.TTS_SETTINGS")) }
        )

        val both = col.card("Phone and laptop")
        both.flag(
            "My laptop reads chat apps", Store.LEAVE_CHATS, false,
            "Turn this on while WhatsApp, Telegram and similar apps are read by your laptop, so nothing is read twice."
        )
        both.line("Copy your choices to the laptop app, or bring them from it.")
        both.pair(
            button("Save settings") {
                pick(Intent(Intent.ACTION_CREATE_DOCUMENT).putExtra(Intent.EXTRA_TITLE, "notification-reader-settings.json"), "application/json", SAVE)
            },
            button("Load settings") { pick(Intent(Intent.ACTION_OPEN_DOCUMENT), "*/*", LOAD) }
        )

        val help = col.card("If it stops by itself")
        help.line("Some phones close apps to save battery. Find Notification Reader in this list and allow it to run without limits.")
        help.action(button("Battery settings") { open(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) })

        col.line("Your messages stay on this phone. This app has no internet permission.").setPadding(dp(4), dp(20), dp(4), 0)
        // Keeps the last line current while this screen is open.
        store.watch { if (it == "last") runOnUiThread(::refresh) }
    }

    private fun LinearLayout.flag(label: String, key: String, default: Boolean, note: String? = null) =
        toggle(label, store.flag(key, default), note) { store.setFlag(key, it) }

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

    override fun onResume() {
        super.onResume()
        enabled.isChecked = store.enabled
        refresh()
    }

    private fun refresh() {
        val allowed = getSystemService(NotificationManager::class.java).isNotificationListenerAccessGranted(listener)
        if (allowed && ReaderService.current == null) NotificationListenerService.requestRebind(listener)
        val noSound = getSystemService(AudioManager::class.java).getStreamVolume(AudioManager.STREAM_MUSIC) == 0
        status.text = when {
            !allowed -> "Android has to allow this app to see your notifications. Tap the button and switch on Notification Reader."
            !store.enabled -> "Reading is switched off."
            noSound -> "Your media volume is at zero, so you will not hear anything."
            !store.rule(Store.APPS).default -> "Reading only the apps you chose."
            else -> "Reading everything that arrives in your notification drawer."
        }
        last.text = "Last notification: ${store.last}"
        last.visibility = if (allowed && store.last.isNotEmpty()) View.VISIBLE else View.GONE
        setup.forEach { it.visibility = if (allowed) View.GONE else View.VISIBLE }
        ready.visibility = if (allowed) View.VISIBLE else View.GONE
    }

    private fun open(i: Intent) = try { startActivity(i) } catch (e: ActivityNotFoundException) {
        toast("This phone does not have that settings page.")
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
                recreate()
            }
        } catch (e: Exception) {
            toast(if (code == SAVE) "The file could not be saved." else "This is not a Notification Reader settings file. Nothing was changed.")
        }
    }

    private fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_LONG).show()

    override fun onDestroy() {
        store.watch(null)
        speaker.onNoVoice = null
        speaker.close()
        super.onDestroy()
    }

    private companion object {
        const val SAVE = 1
        const val LOAD = 2
    }
}
