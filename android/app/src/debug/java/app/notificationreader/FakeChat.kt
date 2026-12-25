package app.notificationreader

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Person
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** Test builds only. Posts notifications the way WhatsApp does: each update repeats the older messages. */
class FakeChat : BroadcastReceiver() {
    override fun onReceive(ctx: Context, i: Intent) {
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel("chat", "Chat", NotificationManager.IMPORTANCE_DEFAULT))
        val ravi = Person.Builder().setName("Ravi").build()
        val sita = Person.Builder().setName("Sita").build()
        val me = Person.Builder().setName("Me").build()
        // Two messages in the same second, then the user's own reply, then one more.
        val t = 1_700_000_000_000L
        val all = listOf(
            Triple("first message", t, ravi), Triple("second message", t, sita),
            Triple("my own reply", t + 5000, null), Triple("third message", t + 9000, ravi)
        )
        val step = i.getIntExtra("step", 1)
        val style = Notification.MessagingStyle(me).setGroupConversation(true)
            .setConversationTitle(if (step == 1) "Trip" else "Trip ($step messages)")
        all.take(step).forEach { (text, time, who) -> style.addMessage(text, time, who) }
        fun builder() = Notification.Builder(ctx, "chat").setSmallIcon(R.drawable.ic_tile).setGroup("g")
        nm.notify(2, builder().setContentTitle("Chats").setContentText("$step messages from 1 chat").setGroupSummary(true).build())
        nm.notify(1, builder().setStyle(style).build())
    }
}
