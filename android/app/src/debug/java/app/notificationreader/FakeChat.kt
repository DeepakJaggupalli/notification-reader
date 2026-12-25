package app.notificationreader

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Person
import android.app.RemoteInput
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build

/**
 * Test builds only. Posts notifications the way WhatsApp does: each update repeats the older messages,
 * messages can be answered, and calls ring.
 */
class FakeChat : BroadcastReceiver() {
    override fun onReceive(ctx: Context, i: Intent) {
        val answer = RemoteInput.getResultsFromIntent(i)?.getCharSequence("answer")
        if (answer != null) return ctx.testLog("ANSWER $answer")
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel("chat", "Chat", NotificationManager.IMPORTANCE_DEFAULT))
        when (i.getStringExtra("call")) {
            "start" -> nm.notify(3, call(ctx))
            "end" -> nm.cancel(3)
            else -> messages(ctx, nm, i.getIntExtra("step", 1))
        }
    }

    private fun messages(ctx: Context, nm: NotificationManager, step: Int) {
        val ravi = Person.Builder().setName("Ravi").build()
        val sita = Person.Builder().setName("Sita").build()
        val me = Person.Builder().setName("Me").build()
        // Two messages in the same second, then the user's own reply, then one more.
        val t = 1_700_000_000_000L
        val all = listOf(
            Triple("first message", t, ravi), Triple("second message", t, sita),
            Triple("my own reply", t + 5000, null), Triple("third message", t + 9000, ravi),
            Triple("are you coming", t + 12000, sita)
        )
        val style = Notification.MessagingStyle(me).setGroupConversation(true)
            .setConversationTitle(if (step == 1) "Trip" else "Trip ($step messages)")
        all.take(step).forEach { (text, time, who) -> style.addMessage(text, time, who) }
        val mutable = if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0
        val reply = Notification.Action.Builder(
            null, "Reply", PendingIntent.getBroadcast(ctx, 0, Intent(ctx, FakeChat::class.java), PendingIntent.FLAG_UPDATE_CURRENT or mutable)
        ).addRemoteInput(RemoteInput.Builder("answer").build()).build()
        fun builder() = Notification.Builder(ctx, "chat").setSmallIcon(R.drawable.ic_tile).setGroup("g")
        nm.notify(2, builder().setContentTitle("Chats").setContentText("$step messages from 1 chat").setGroupSummary(true).build())
        nm.notify(1, builder().setStyle(style).addAction(reply).build())
    }

    private fun call(ctx: Context) = Notification.Builder(ctx, "chat").setSmallIcon(R.drawable.ic_tile)
        .setContentTitle("Ravi").setContentText("Incoming voice call").setCategory(Notification.CATEGORY_CALL).setOngoing(true)
        .setFullScreenIntent(PendingIntent.getActivity(ctx, 0, Intent(ctx, FakeHome::class.java), PendingIntent.FLAG_IMMUTABLE), true)
        .build()
}
