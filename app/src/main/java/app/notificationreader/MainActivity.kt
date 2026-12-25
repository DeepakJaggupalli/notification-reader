package app.notificationreader

import android.app.Activity
import android.app.NotificationManager
import android.app.TimePickerDialog
import android.content.ComponentName
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.view.View
import android.widget.Button
import android.widget.SeekBar
import android.widget.TextView
import android.widget.Toast

class MainActivity : Activity() {
    private lateinit var store: Store
    private lateinit var speaker: Speaker
    private lateinit var status: TextView
    private lateinit var allow: Button
    private lateinit var restricted: Button

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        store = Store(this)
        speaker = Speaker(this)
        val col = page()

        switchRow(col, "Read notifications aloud", store.enabled) {
            store.setFlag(Store.ENABLED, it)
            if (!it) ReaderService.current?.stopSpeaking()
        }
        status = note(col, "")
        allow = button(col, "Allow notification access") {
            startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))
        }
        restricted = button(col, "Blocked? Open App info, then the three-dot menu, Allow restricted settings") {
            startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
        }
        button(col, "Read my notifications now") {
            val spoken = ReaderService.current?.readDrawer()
            if (spoken == null || spoken == 0) Toast.makeText(
                this,
                if (spoken == null) "Allow notification access first." else "Nothing to read right now.",
                Toast.LENGTH_LONG
            ).show()
        }
        button(col, "Choose apps and chats") { startActivity(Intent(this, AppsActivity::class.java)) }

        heading(col, "Privacy")
        switchRow(col, "Skip OTPs and codes", store.flag(Store.OTP, true)) { store.setFlag(Store.OTP, it) }
        switchRow(col, "Only with headphones or Bluetooth", store.flag(Store.HEADPHONES, false)) { store.setFlag(Store.HEADPHONES, it) }
        switchRow(col, "Say only who it is from", store.flag(Store.NAME_ONLY, false)) { store.setFlag(Store.NAME_ONLY, it) }

        heading(col, "Quiet times")
        switchRow(col, "Stay quiet in silent mode", store.flag(Store.SILENT, true)) { store.setFlag(Store.SILENT, it) }
        switchRow(col, "Quiet hours", store.flag(Store.QUIET, false)) { store.setFlag(Store.QUIET, it) }
        timeButton(col, "From", Store.QUIET_START, 22 * 60)
        timeButton(col, "Until", Store.QUIET_END, 7 * 60)

        heading(col, "Voice")
        val speed = note(col, "")
        fun show(v: Int) { speed.text = "Speed: $v%" }
        show(store.number(Store.SPEED, 100))
        col.addView(SeekBar(this).apply {
            max = 150
            progress = store.number(Store.SPEED, 100) - 50
            contentDescription = "Speech speed"
            minimumHeight = dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: SeekBar, v: Int, user: Boolean) {
                    show(v + 50)
                    store.setNumber(Store.SPEED, v + 50)
                }
                override fun onStartTrackingTouch(s: SeekBar) {}
                override fun onStopTrackingTouch(s: SeekBar) {}
            })
        })
        button(col, "Test voice") {
            if (!speaker.say("This is how your notifications will sound."))
                Toast.makeText(this, "This phone has no working voice. Install Speech Services by Google.", Toast.LENGTH_LONG).show()
        }
        button(col, "Stop talking") { speaker.stop(); ReaderService.current?.stopSpeaking() }
        note(col, "Your messages stay on this phone. This app has no internet permission.")
    }

    private fun timeButton(col: android.widget.LinearLayout, label: String, key: String, default: Int) {
        fun text() = store.number(key, default).let { "$label %02d:%02d".format(it / 60, it % 60) }
        lateinit var b: Button
        b = button(col, text()) {
            val t = store.number(key, default)
            TimePickerDialog(this, { _, h, m -> store.setNumber(key, h * 60 + m); b.text = text() }, t / 60, t % 60, true).show()
        }
    }

    override fun onResume() {
        super.onResume()
        val ok = getSystemService(NotificationManager::class.java)
            .isNotificationListenerAccessGranted(ComponentName(this, ReaderService::class.java))
        val off = store.set(Store.OFF).size
        status.text = when {
            !ok -> "Notification access is needed before anything can be read."
            off == 0 -> "Ready. Reading everything in your notification drawer."
            else -> "Ready. Reading every app except $off you switched off."
        }
        allow.visibility = if (ok) View.GONE else View.VISIBLE
        restricted.visibility = allow.visibility
    }

    override fun onDestroy() { speaker.close(); super.onDestroy() }
}
