package app.notificationreader

import android.app.Activity
import android.os.Bundle
import android.view.Gravity
import android.widget.FrameLayout

/** Test builds only. Shows the home screen widget without a home screen. */
class FakeHome : Activity() {
    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        val frame = FrameLayout(this)
        val d = resources.displayMetrics.density
        frame.addView(
            Widget.views(this).apply(applicationContext, frame),
            FrameLayout.LayoutParams((240 * d).toInt(), (64 * d).toInt(), Gravity.CENTER)
        )
        setContentView(frame)
    }
}
