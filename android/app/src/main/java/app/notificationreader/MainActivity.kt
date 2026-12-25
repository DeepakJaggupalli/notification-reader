package app.notificationreader

import android.app.AlertDialog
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
import android.widget.Switch
import android.widget.TextView
import java.util.Calendar
import java.util.Date

class MainActivity : Page() {
    private lateinit var enabled: Switch
    private lateinit var status: TextView
    private lateinit var last: TextView
    private lateinit var setup: List<View>
    private lateinit var ready: LinearLayout
    private lateinit var recent: Button
    private lateinit var pause: Button
    private lateinit var apps: TextView

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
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
            top.action(button("Allow notification access", primary = true) { if (store.agreed) openAccess() else agree() })
        ) + if (resources.getBoolean(R.bool.play)) emptyList() else listOf(
            top.line("Does Android say this is a restricted setting? Open App info, tap the three dots at the top, choose Allow restricted settings, then come back and try again."),
            top.action(button("Open App info") {
                open(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:$packageName")))
            })
        )
        ready = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        recent = button("Recent") { startActivity(Intent(this, RecentActivity::class.java)) }
        pause = button("Pause") { if (store.paused) goOn() else choosePause() }
        ready.beside(
            button("Read my notifications now", primary = true) { readNow(this) },
            button("Stop talking") { ReaderService.current?.stopSpeaking() }
        )
        ready.beside(recent, pause)
        top.addView(ready)

        val settings = col.card("Settings")
        apps = settings.row("Apps and chats", "") { startActivity(Intent(this, AppsActivity::class.java)) }
        for (page in SettingsActivity.PAGES) settings.row(page.title, page.about) {
            startActivity(Intent(this, SettingsActivity::class.java).putExtra("page", page.title))
        }
        settings.row("Privacy policy", "This app has no internet permission. The voice app of your phone gets the words to speak.") {
            startActivity(Intent(this, PrivacyActivity::class.java))
        }

        // Keeps the last line current while this screen is open.
        store.watch { if (it == "last") runOnUiThread(::refresh) }
        if (!store.agreed && b == null) agree()
    }

    private fun agree() = startActivity(Intent(this, AgreeActivity::class.java))

    private fun choosePause() {
        fun inMinutes(m: Int) = System.currentTimeMillis() + m * 60_000L
        val morning = Calendar.getInstance().apply {
            set(Calendar.HOUR_OF_DAY, 7); set(Calendar.MINUTE, 0); set(Calendar.SECOND, 0)
            if (timeInMillis <= System.currentTimeMillis()) add(Calendar.DATE, 1)
        }.timeInMillis
        val choices = listOf(
            "30 minutes" to inMinutes(30), "1 hour" to inMinutes(60), "2 hours" to inMinutes(120),
            "Until ${DateFormat.getTimeFormat(this).format(Date(morning))}" to morning
        )
        AlertDialog.Builder(this).setTitle("Pause for how long?")
            .setItems(choices.map { it.first }.toTypedArray()) { _, i ->
                store.pausedUntil = choices[i].second
                ReaderService.current?.pause()
                refresh()
            }.show()
    }

    private fun goOn() {
        store.pausedUntil = 0
        refresh()
    }

    override fun onResume() {
        super.onResume()
        enabled.isChecked = store.enabled
        refresh()
    }

    private fun refresh() {
        val access = accessAllowed()
        val allowed = access && store.agreed
        if (access && ReaderService.current == null) NotificationListenerService.requestRebind(listener)
        val noSound = getSystemService(AudioManager::class.java).getStreamVolume(AudioManager.STREAM_MUSIC) == 0
        val rule = store.rule(Store.APPS)
        enabled.isEnabled = store.agreed
        status.text = when {
            !store.agreed -> "Reading is off. Tap the button to see what this app does with your notifications."
            !allowed -> "Android has to allow this app to see your notifications. Tap the button and switch on Notification Reader."
            !store.enabled -> "Reading is switched off."
            store.paused -> "Paused until ${DateFormat.getTimeFormat(this).format(Date(store.pausedUntil))}."
            noSound -> "Your media volume is at zero, so you will not hear anything."
            !rule.default -> "Reading only the apps you chose."
            else -> "Reading everything that arrives in your notification drawer."
        }
        last.text = "Last notification: ${store.last}"
        last.visibility = if (allowed && store.last.isNotEmpty()) View.VISIBLE else View.GONE
        setup.forEach { it.visibility = if (allowed) View.GONE else View.VISIBLE }
        ready.visibility = if (allowed) View.VISIBLE else View.GONE
        val missed = ReaderService.current?.missed?.size ?: 0
        recent.text = if (missed == 0) "Recent" else "Recent ($missed missed)"
        pause.text = if (store.paused) "Go on reading" else "Pause"
        apps.text = when {
            !rule.default -> "Only the apps you switched on are read"
            rule.off.isEmpty() -> "Every app is read"
            else -> "Not read: ${rule.off.sorted().joinToString(", ")}"
        }
    }

    override fun onDestroy() {
        store.watch(null)
        super.onDestroy()
    }
}
