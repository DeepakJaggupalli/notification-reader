package app.notificationreader

import android.content.Intent
import android.os.Bundle

/** Tells what the app does with notifications and asks for a yes. Leaving this page in any other way is not a yes. */
class AgreeActivity : Page() {
    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        val col = page("Before you start", back = true)
        val what = col.card()
        what.line(
            "Notification Reader uses the notifications of the apps on this phone to read them aloud, even when the app is closed or not in use.",
            muted = false
        )
        what.line(
            "It sees which app sent one, the names of people and chats, the text, and who is calling. This can include private messages and codes. It also looks at the list of apps on this phone, so that you can choose which ones are read."
        )
        val then = col.card("What happens with them")
        for (s in listOf(
            "The voice app of your phone, for example Speech Services by Google, gets the words and speaks them. Some voices use the internet for that. It has its own privacy policy.",
            "What came in lately stays in memory until the app stops or the phone restarts, so that you can hear it again.",
            "The names of apps and chats, and the titles of other notifications, such as the sender of a mail, are stored on this phone. You choose from them what is read.",
            "Nothing is sent to the developer. The app has no internet permission, no ads and no tracking."
        )) then.line("•  $s")
        then.action(button("Privacy policy") { startActivity(Intent(this, PrivacyActivity::class.java)) })
        col.line("People near you can hear what is read. You can take your agreement back at any time, on the page Privacy policy.").setPadding(dp(4), dp(16), dp(4), 0)
        col.line("Do you agree that Notification Reader uses your notifications in this way?", muted = false).setPadding(dp(4), dp(16), dp(4), dp(8))
        col.beside(
            button("Not now") { finish() },
            button("Agree", primary = true) {
                store.setFlag(Store.AGREED, true)
                ReaderService.current?.begin()
                if (!accessAllowed()) openAccess()
                finish()
            }
        )
    }
}
