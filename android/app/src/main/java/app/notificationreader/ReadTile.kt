package app.notificationreader

import android.service.quicksettings.Tile
import android.service.quicksettings.TileService

/** A button in the quick settings panel: one tap stops the talking, another starts it again. */
class ReadTile : TileService() {
    override fun onStartListening() = show()

    override fun onClick() {
        val store = Store(this)
        store.setFlag(Store.ENABLED, !store.enabled)
        if (!store.enabled) ReaderService.current?.stopSpeaking()
        show()
    }

    private fun show() {
        val tile = qsTile ?: return
        tile.state = if (Store(this).enabled) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        tile.updateTile()
    }
}
