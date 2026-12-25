package app.notificationreader

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import android.widget.RemoteViews
import android.widget.Toast

private const val ASKS_FIRST = "Open Notification Reader first. It asks whether it may use your notifications."

/** Reads the notification drawer aloud. Used by every button that does this. */
fun readNow(ctx: Context) {
    val problem = if (!Store(ctx).agreed) ASKS_FIRST else when (ReaderService.current?.readDrawer()) {
        null -> "Android has not started the reader yet. Open Notification Reader and try again."
        0 -> "Nothing to read right now."
        else -> return
    }
    Toast.makeText(ctx, problem, Toast.LENGTH_LONG).show()
}

/** Quick settings: one tap switches the reading off, another starts it again. */
class ReadTile : TileService() {
    private val store by lazy { Store(this) }
    private val on get() = store.agreed && store.enabled && !store.paused

    override fun onStartListening() = show()

    override fun onClick() {
        if (!store.agreed) return Toast.makeText(this, ASKS_FIRST, Toast.LENGTH_LONG).show()
        store.setFlag(Store.ENABLED, !on)
        store.pausedUntil = 0
        if (!on) ReaderService.current?.stopSpeaking()
        show()
    }

    private fun show() {
        val tile = qsTile ?: return
        tile.state = if (on) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.updateTile()
    }
}

/** Quick settings: one tap reads the drawer aloud, another stops it. */
class NowTile : TileService() {
    override fun onStartListening() {
        val tile = qsTile ?: return
        tile.state = Tile.STATE_INACTIVE
        tile.updateTile()
    }

    override fun onClick() {
        val reader = ReaderService.current
        if (reader?.talking == true) reader.stopSpeaking()
        // Nobody should hear the messages of a phone they cannot unlock.
        else if (isLocked) unlockAndRun { readNow(this) }
        else readNow(this)
    }
}

/** Home screen: a button to read the drawer aloud, and one to stop. */
class Widget : AppWidgetProvider() {
    override fun onUpdate(ctx: Context, manager: AppWidgetManager, ids: IntArray) = manager.updateAppWidget(ids, views(ctx))

    override fun onReceive(ctx: Context, i: Intent) = when (i.action) {
        READ -> readNow(ctx)
        STOP -> ReaderService.current?.stopSpeaking() ?: Unit
        else -> super.onReceive(ctx, i)
    }

    companion object {
        private const val READ = "read"
        private const val STOP = "stop"

        fun views(ctx: Context) = RemoteViews(ctx.packageName, R.layout.widget).apply {
            for ((view, action) in listOf(R.id.read to READ, R.id.stop to STOP)) setOnClickPendingIntent(
                view, PendingIntent.getBroadcast(ctx, 0, Intent(ctx, Widget::class.java).setAction(action), PendingIntent.FLAG_IMMUTABLE)
            )
        }
    }
}
