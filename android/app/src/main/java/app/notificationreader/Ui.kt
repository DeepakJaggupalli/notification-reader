package app.notificationreader

import android.app.Activity
import android.app.AlertDialog
import android.app.NotificationManager
import android.content.ActivityNotFoundException
import android.content.ComponentName
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.text.InputType
import android.text.SpannableStringBuilder
import android.text.Spanned
import android.text.TextUtils
import android.text.style.ForegroundColorSpan
import android.text.style.RelativeSizeSpan
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.WindowInsets
import android.widget.Button
import android.widget.EditText
import android.widget.ImageButton
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast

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
            background = ripple(null, null)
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
        val all = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            addView(bar)
            addView(ScrollView(this@Page).apply { addView(col) }, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f))
        }
        // From Android 15 on, a page lies behind the bars of the phone and has to leave room for them itself.
        if (Build.VERSION.SDK_INT >= 35) all.setOnApplyWindowInsetsListener { v, insets ->
            val bars = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
            v.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            testLog("BARS ${bars.top} ${bars.bottom}")
            WindowInsets.CONSUMED
        }
        setContentView(all)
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

    protected fun TextView.shorten(lines: Int) {
        maxLines = lines
        ellipsize = TextUtils.TruncateAt.END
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

    protected fun LinearLayout.flag(label: String, key: String, default: Boolean, note: String? = null) =
        toggle(label, store.flag(key, default), note) { store.setFlag(key, it) }

    /** A part of a card that can be tapped, to be filled with lines. */
    protected fun LinearLayout.row(click: () -> Unit): LinearLayout {
        val row = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.CENTER_VERTICAL
            minimumHeight = dp(52)
            background = ripple(null, ColorDrawable(Color.WHITE))
            setOnClickListener { click() }
        }
        addView(row, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
        return row
    }

    /** A row with a name and what it does or is set to. Returns the second line. */
    protected fun LinearLayout.row(name: String, note: String, click: () -> Unit): TextView {
        val row = row(click)
        row.line(name, muted = false).setPadding(0, dp(8), 0, 0)
        return row.line(note).apply { setPadding(0, 0, 0, dp(8)) }
    }

    protected fun LinearLayout.slider(label: String, key: String, default: Int) {
        val value = line("", muted = false)
        fun show(v: Int) { value.text = "$label: $v%" }
        show(store.number(key, default))
        addView(SeekBar(context).apply {
            min = Store.range(key).first
            max = Store.range(key).last
            progress = store.number(key, default)
            contentDescription = label
            minimumHeight = dp(48)
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: SeekBar, v: Int, user: Boolean) {
                    show(v)
                    store.setNumber(key, v)
                }
                override fun onStartTrackingTouch(s: SeekBar) {}
                override fun onStopTrackingTouch(s: SeekBar) {}
            })
        })
    }

    /** A window to type something in. more adds to it, below the text box. */
    protected fun ask(
        title: String, note: String, text: String, hint: String, lines: Int = 1, ok: String = "Save",
        more: LinearLayout.(EditText) -> Unit = {}, done: (String) -> Unit
    ) {
        val box = EditText(this).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_CAP_SENTENCES or InputType.TYPE_TEXT_FLAG_MULTI_LINE
            minLines = lines
            maxLines = 8
            this.hint = hint
            setText(text)
            setSelection(text.length)
        }
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), 0, dp(20), 0)
            addView(box)
            more(box)
        }
        AlertDialog.Builder(this).setTitle(title).setMessage(note).setView(column)
            .setPositiveButton(ok) { _, _ -> done(box.text.toString().trim()) }
            .setNegativeButton("Cancel", null).show()
    }

    protected fun toast(s: String) = Toast.makeText(this, s, Toast.LENGTH_LONG).show()

    protected fun open(i: Intent) = try { startActivity(i) } catch (e: ActivityNotFoundException) {
        toast("This phone does not have that page.")
    }

    protected val listener by lazy { ComponentName(this, ReaderService::class.java) }
    protected fun accessAllowed() = getSystemService(NotificationManager::class.java).isNotificationListenerAccessGranted(listener)

    /** Android's list of the apps that may see notifications. */
    protected fun openAccess() = open(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))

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
            else shape(getColor(R.color.card), getColor(R.color.line)), null
        )
        setOnClickListener { click() }
    }

    protected fun LinearLayout.action(b: View): View {
        addView(b, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = dp(6); bottomMargin = dp(6) })
        return b
    }

    /** Buttons next to each other, all equally wide. */
    protected fun LinearLayout.beside(vararg views: View) {
        val row = LinearLayout(context)
        for (v in views) row.addView(v, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f).apply {
            if (v !== views.last()) marginEnd = dp(8)
        })
        action(row)
    }

    private fun shape(fill: Int, edge: Int) = GradientDrawable().apply {
        setColor(fill)
        setStroke(dp(1), edge)
        cornerRadius = dp(12).toFloat()
    }

    /** The mask limits the effect to its shape when there is no content. */
    private fun ripple(content: Drawable?, mask: Drawable?) =
        RippleDrawable(ColorStateList.valueOf(getColor(R.color.muted) and 0x33FFFFFF), content, mask)
}
