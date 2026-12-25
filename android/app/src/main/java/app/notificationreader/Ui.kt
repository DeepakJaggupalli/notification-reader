package app.notificationreader

import android.app.Activity
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.os.Bundle
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.Button
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView

/** The pieces every screen is built from, so they all look the same. */
abstract class Page : Activity() {
    protected lateinit var store: Store

    override fun onCreate(b: Bundle?) {
        super.onCreate(b)
        store = Store(this)
    }

    protected fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    /** Title bar plus a scrolling column. Returns the column. */
    protected fun page(title: String, back: Boolean): LinearLayout {
        val bar = LinearLayout(this).apply {
            gravity = Gravity.CENTER_VERTICAL
            setPadding(dp(if (back) 8 else 20), dp(12), dp(20), dp(8))
        }
        if (back) bar.addView(ImageButton(this).apply {
            setImageResource(R.drawable.ic_back)
            contentDescription = "Back"
            background = ripple(null)
            setOnClickListener { finish() }
        }, LinearLayout.LayoutParams(dp(48), dp(48)))
        bar.addView(TextView(this).apply {
            text = title
            textSize = if (back) 20f else 26f
            setTextColor(getColor(R.color.text))
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            isAccessibilityHeading = true
        })
        val col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), 0, dp(16), dp(32))
        }
        setContentView(LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(bar)
            addView(ScrollView(this@Page).apply { addView(col) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        })
        return col
    }

    protected fun LinearLayout.card(title: String? = null): LinearLayout {
        if (title != null) addView(TextView(context).apply {
            text = title
            textSize = 14f
            setTextColor(getColor(R.color.muted))
            typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
            isAccessibilityHeading = true
            setPadding(dp(4), dp(20), 0, dp(8))
        })
        val card = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            background = shape(getColor(R.color.card), getColor(R.color.line))
            setPadding(dp(16), dp(8), dp(16), dp(8))
        }
        addView(card, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        return card
    }

    protected fun LinearLayout.line(s: String, muted: Boolean = true): TextView = TextView(context).apply {
        text = s
        textSize = if (muted) 14f else 16f
        setTextColor(getColor(if (muted) R.color.muted else R.color.text))
        setPadding(0, dp(6), 0, dp(6))
        this@line.addView(this)
    }

    protected fun LinearLayout.toggle(
        label: String, on: Boolean, note: String? = null, icon: Drawable? = null, change: (Boolean) -> Unit
    ): Switch = Switch(context).apply {
        text = SpannableStringBuilder(label).apply {
            if (note != null) {
                append("\n$note")
                setSpan(RelativeSizeSpan(0.85f), label.length, length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
                setSpan(ForegroundColorSpan(getColor(R.color.muted)), label.length, length, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE)
            }
        }
        textSize = 16f
        setTextColor(getColor(R.color.text))
        minHeight = dp(52)
        switchPadding = dp(12)
        setPadding(0, dp(6), 0, dp(6))
        if (icon != null) {
            icon.setBounds(0, 0, dp(32), dp(32))
            setCompoundDrawablesRelative(icon, null, null, null)
            compoundDrawablePadding = dp(12)
        }
        isChecked = on
        setOnCheckedChangeListener { _, v -> change(v) }
        this@toggle.addView(this, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
    }

    protected fun button(label: String, primary: Boolean = false, click: () -> Unit) = Button(this).apply {
        text = label
        isAllCaps = false
        textSize = 15f
        stateListAnimator = null
        minHeight = dp(48)
        setPadding(dp(12), dp(8), dp(12), dp(8))
        setTextColor(getColor(if (primary) R.color.on_accent else R.color.accent))
        background = ripple(
            if (primary) shape(getColor(R.color.accent), getColor(R.color.accent))
            else shape(getColor(R.color.card), getColor(R.color.line))
        )
        setOnClickListener { click() }
    }

    protected fun LinearLayout.action(b: View): View {
        addView(b, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6); bottomMargin = dp(6) })
        return b
    }

    protected fun LinearLayout.pair(a: View, b: View) {
        val row = LinearLayout(context)
        row.addView(a, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f).apply { marginEnd = dp(8) })
        row.addView(b, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f))
        action(row)
    }

    private fun shape(fill: Int, edge: Int) = GradientDrawable().apply {
        setColor(fill)
        setStroke(dp(1), edge)
        cornerRadius = dp(12).toFloat()
    }

    private fun ripple(content: Drawable?) =
        RippleDrawable(ColorStateList.valueOf(getColor(R.color.muted) and 0x33FFFFFF), content, null)
}
