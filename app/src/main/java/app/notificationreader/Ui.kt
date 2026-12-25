package app.notificationreader

import android.app.Activity
import android.graphics.Typeface
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView

/** Small helpers so every screen looks the same. */
fun Activity.dp(v: Int) = (v * resources.displayMetrics.density).toInt()

fun Activity.page(): LinearLayout {
    val col = LinearLayout(this).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(20), dp(12), dp(20), dp(32))
    }
    setContentView(ScrollView(this).apply { addView(col) })
    return col
}

fun Activity.heading(col: LinearLayout, s: String) = col.addView(TextView(this).apply {
    text = s
    textSize = 14f
    setTypeface(typeface, Typeface.BOLD)
    setPadding(0, dp(24), 0, dp(4))
})

fun Activity.note(col: LinearLayout, s: String): TextView {
    val t = TextView(this).apply { text = s; textSize = 14f; alpha = 0.75f; setPadding(0, dp(4), 0, dp(8)) }
    col.addView(t)
    return t
}

fun Activity.switchRow(col: LinearLayout, label: String, on: Boolean, change: (Boolean) -> Unit): Switch {
    val s = Switch(this).apply {
        text = label
        textSize = 17f
        minHeight = dp(52)
        isChecked = on
        setOnCheckedChangeListener { _, v -> change(v) }
    }
    col.addView(s, LinearLayout.LayoutParams(-1, -2))
    return s
}

fun Activity.button(col: LinearLayout, label: String, click: (View) -> Unit): Button {
    val b = Button(this).apply { text = label; isAllCaps = false; textSize = 16f; setOnClickListener(click) }
    col.addView(b, LinearLayout.LayoutParams(-1, -2))
    return b
}
