package com.rahvpn.app

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.SweepGradient
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.View
import android.view.animation.LinearInterpolator

/** رنگ‌ها و ابزارهای ظاهر نئونی شیشه‌ای (طرح ۰٫۱۱). */
object Neon {
    val BG_TOP = Color.rgb(11, 18, 34); val BG_BOTTOM = Color.rgb(6, 10, 20)
    val FG = Color.rgb(226, 232, 240); val DIM = Color.rgb(140, 155, 180)
    val CYAN = Color.rgb(34, 211, 238); val VIOLET = Color.rgb(168, 85, 247); val SKY = Color.rgb(125, 211, 252)
    val AMBER = Color.rgb(251, 191, 36); val RED = Color.rgb(248, 113, 113); val GREEN = Color.rgb(74, 222, 128)
    val GLASS = Color.argb(20, 255, 255, 255); val GLASS_BORDER = Color.argb(38, 255, 255, 255)
    val SLATE = Color.rgb(71, 85, 105)

    fun bg() = GradientDrawable(GradientDrawable.Orientation.TOP_BOTTOM, intArrayOf(BG_TOP, BG_BOTTOM))

    /** کارت شیشه‌ای: پس‌زمینهٔ نیمه‌شفاف با حاشیهٔ روشن نازک. */
    fun glass(c: Context, radiusDp: Int = 16, fill: Int = GLASS, border: Int = GLASS_BORDER) = GradientDrawable().apply {
        val d = c.resources.displayMetrics.density
        setColor(fill); cornerRadius = radiusDp * d; setStroke((1 * d).toInt().coerceAtLeast(1), border)
    }

    fun mix(a: Int, b: Int, t: Float): Int {
        val u = t.coerceIn(0f, 1f)
        return Color.argb((Color.alpha(a) + (Color.alpha(b) - Color.alpha(a)) * u).toInt(),
            (Color.red(a) + (Color.red(b) - Color.red(a)) * u).toInt(),
            (Color.green(a) + (Color.green(b) - Color.green(a)) * u).toInt(),
            (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * u).toInt())
    }
    fun alpha(c: Int, a: Int) = Color.argb(a.coerceIn(0, 255), Color.red(c), Color.green(c), Color.blue(c))

    /** مسیر صاعقه در جعبهٔ ۲۴×۲۴ (مقیاس با s، مرکز cx,cy). */
    fun bolt(cx: Float, cy: Float, s: Float): Path {
        val k = s / 24f; val ox = cx - 12 * k; val oy = cy - 12 * k
        return Path().apply {
            moveTo(ox + 13.5f * k, oy + 1.5f * k); lineTo(ox + 4.5f * k, oy + 13.5f * k); lineTo(ox + 11f * k, oy + 13.5f * k)
            lineTo(ox + 9.5f * k, oy + 22.5f * k); lineTo(ox + 19.5f * k, oy + 9.5f * k); lineTo(ox + 12.8f * k, oy + 9.5f * k); close()
        }
    }
}

/** دکمهٔ گوی نئونی بزرگ: حلقهٔ گرادیان فیروزه‌ای-بنفش، هالهٔ نور، صاعقه در وسط. */
class OrbButton(c: Context) : View(c) {
    enum class St { Off, Connecting, On }
    var state = St.Off
        set(v) { if (field != v) { field = v; restart(); invalidate() } }

    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val m = Matrix()
    private var angle = 0f; private var phase = 0f
    private var anim: ValueAnimator? = null

    init { isClickable = true; isFocusable = true }

    override fun onAttachedToWindow() { super.onAttachedToWindow(); restart() }
    override fun onDetachedFromWindow() { anim?.cancel(); anim = null; super.onDetachedFromWindow() }
    override fun setEnabled(enabled: Boolean) { super.setEnabled(enabled); alpha = if (enabled) 1f else 0.45f }

    private fun restart() {
        anim?.cancel(); anim = null
        if (!isAttachedToWindow) return
        val dur = when (state) { St.Connecting -> 1400L; St.On -> 9000L; St.Off -> 0L }
        if (dur == 0L) { angle = 0f; phase = 0f; return }
        anim = ValueAnimator.ofFloat(0f, 360f).apply {
            duration = dur; repeatCount = ValueAnimator.INFINITE; interpolator = LinearInterpolator()
            addUpdateListener { angle = it.animatedValue as Float; phase = (it.animatedFraction * 2 * Math.PI).toFloat(); invalidate() }
            start()
        }
    }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val cx = w / 2; val cy = h / 2; val R = minOf(w, h) / 2
        val live = state != St.Off
        val c1 = if (live) Neon.CYAN else Neon.SLATE; val c2 = if (live) Neon.VIOLET else Neon.mix(Neon.SLATE, Neon.VIOLET, 0.25f)

        // هالهٔ نور پشت گوی
        val pulse = if (state == St.Connecting) 0.5f + 0.5f * Math.sin(phase * 2.0).toFloat() else 1f
        val glowA = when (state) { St.On -> 120; St.Connecting -> (60 + 70 * pulse).toInt(); St.Off -> 28 }
        p.style = Paint.Style.FILL
        p.shader = RadialGradient(cx, cy, R, intArrayOf(Neon.alpha(Neon.mix(c1, c2, 0.5f), glowA), Neon.alpha(c2, glowA / 3), Color.TRANSPARENT),
            floatArrayOf(0.55f, 0.8f, 1f), Shader.TileMode.CLAMP)
        cv.drawCircle(cx, cy, R, p)

        // حلقهٔ بیرونی با گرادیان چرخان
        val ringR = R * 0.80f; val sw = 4.5f * d
        val sweep = SweepGradient(cx, cy, intArrayOf(c1, c2, c1, c2, c1), null)
        m.reset(); m.setRotate(angle, cx, cy); sweep.setLocalMatrix(m)
        p.shader = sweep; p.style = Paint.Style.STROKE; p.strokeWidth = sw
        cv.drawCircle(cx, cy, ringR, p)

        // چهار مهرهٔ نورانی روی حلقه (هم‌شکل طرح)
        p.style = Paint.Style.FILL
        for (i in 0 until 4) {
            val a = Math.toRadians((45.0 + 90 * i + angle).toDouble())
            val bx = cx + (ringR * Math.cos(a)).toFloat(); val by = cy + (ringR * Math.sin(a)).toFloat()
            val col = if (i % 2 == 0) c1 else c2
            p.shader = RadialGradient(bx, by, 11 * d, intArrayOf(Neon.alpha(col, if (live) 200 else 90), Color.TRANSPARENT), null, Shader.TileMode.CLAMP)
            cv.drawCircle(bx, by, 11 * d, p)
        }

        // گوی شیشه‌ای داخلی
        val inR = R * 0.64f
        p.shader = RadialGradient(cx - inR * 0.35f, cy - inR * 0.45f, inR * 1.6f,
            intArrayOf(Color.argb(if (live) 110 else 70, 190, 230, 255), Color.argb(70, 60, 90, 130), Color.argb(90, 15, 25, 45)),
            floatArrayOf(0f, 0.55f, 1f), Shader.TileMode.CLAMP)
        cv.drawCircle(cx, cy, inR, p)
        p.shader = null; p.style = Paint.Style.STROKE; p.strokeWidth = 1.2f * d; p.color = Color.argb(if (live) 110 else 60, 255, 255, 255)
        cv.drawCircle(cx, cy, inR, p)
        // انعکاس نور بالای گوی
        p.style = Paint.Style.FILL
        p.shader = LinearGradient(0f, cy - inR, 0f, cy, Color.argb(55, 255, 255, 255), Color.TRANSPARENT, Shader.TileMode.CLAMP)
        cv.drawOval(RectF(cx - inR * 0.72f, cy - inR * 0.92f, cx + inR * 0.72f, cy - inR * 0.05f), p)

        // صاعقه
        val bs = inR * 0.95f
        val bolt = Neon.bolt(cx, cy, bs)
        p.shader = if (live) LinearGradient(0f, cy - bs / 2, 0f, cy + bs / 2, Color.WHITE, Neon.SKY, Shader.TileMode.CLAMP) else null
        p.color = Neon.DIM
        cv.drawPath(bolt, p)
        p.shader = null
    }
}

/** نوع آیکون هر روش. */
enum class Glyph { Auto, Nat64, WireGuard, Masque, Psiphon, Gool, Direct, Outline, Hybrid, Free,
    /** 0.12.2: «کانفیگ‌های BPB» (پنل خود کاربر روی کلادفلر) — ابر */
    Bpb }

/** تراشهٔ شیشه‌ای یک روش اتصال: آیکون رنگی + نام؛ انتخاب‌شده با حاشیهٔ نئونی. */
class ModeChip(c: Context, val glyph: Glyph, val label: String) : View(c) {
    var chosen = false
        set(v) { if (field != v) { field = v; invalidate() } }
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()

    init { isClickable = true; isFocusable = true; contentDescription = "mode $label" }
    override fun setEnabled(enabled: Boolean) { super.setEnabled(enabled); alpha = if (enabled || chosen) 1f else 0.45f }

    private fun color() = when (glyph) {
        Glyph.Auto -> Neon.AMBER; Glyph.Nat64 -> Color.rgb(96, 165, 250); Glyph.WireGuard -> Color.rgb(251, 146, 60)
        Glyph.Masque -> Color.rgb(192, 132, 252); Glyph.Psiphon -> Color.rgb(244, 114, 182)
        Glyph.Gool -> Color.rgb(56, 189, 248); Glyph.Direct -> Color.rgb(52, 211, 153)
        Glyph.Outline -> Color.rgb(45, 212, 191); Glyph.Hybrid -> Color.rgb(250, 204, 21)
        Glyph.Free -> Color.rgb(163, 230, 53); Glyph.Bpb -> Color.rgb(251, 146, 60)
    }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val r = RectF(2 * d, 2 * d, w - 2 * d, h - 2 * d); val rad = 14 * d
        if (chosen) {   // هالهٔ پشت تراشهٔ انتخاب‌شده
            p.style = Paint.Style.FILL; p.shader = null; p.color = Neon.alpha(Neon.CYAN, 26)
            cv.drawRoundRect(RectF(0f, 0f, w, h), rad + 2 * d, rad + 2 * d, p)
        }
        p.style = Paint.Style.FILL; p.shader = LinearGradient(0f, r.top, 0f, r.bottom, Color.argb(30, 255, 255, 255), Color.argb(12, 255, 255, 255), Shader.TileMode.CLAMP)
        cv.drawRoundRect(r, rad, rad, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = (if (chosen) 2f else 1f) * d
        p.shader = if (chosen) LinearGradient(r.left, r.top, r.right, r.bottom, Neon.CYAN, Neon.VIOLET, Shader.TileMode.CLAMP) else null
        p.color = Neon.GLASS_BORDER
        cv.drawRoundRect(r, rad, rad, p); p.shader = null

        val col = color(); val ic = minOf(26 * d, w * 0.42f); val icx = w / 2; val icy = h * 0.40f
        drawGlyph(cv, icx, icy, ic, col, d)

        p.style = Paint.Style.FILL; p.shader = null; p.color = if (chosen) col else Neon.FG
        p.textAlign = Paint.Align.CENTER; p.typeface = if (chosen) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
        p.textSize = 11.5f * d
        val room = w - 8 * d   // نام بلند (WireGuard) در تراشهٔ باریک کوچک‌تر می‌شود تا بریده نشود
        val tw = p.measureText(label); if (tw > room) p.textSize = p.textSize * room / tw
        cv.drawText(label, w / 2, h * 0.80f, p)
    }

    private fun drawGlyph(cv: Canvas, cx: Float, cy: Float, s: Float, col: Int, d: Float) {
        val k = s / 24f; val ox = cx - 12 * k; val oy = cy - 12 * k
        fun X(v: Float) = ox + v * k
        fun Y(v: Float) = oy + v * k
        p.shader = null; p.color = col; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        when (glyph) {
            Glyph.Auto -> { p.style = Paint.Style.FILL; cv.drawPath(Neon.bolt(cx, cy, s), p) }
            Glyph.Nat64 -> {   // درخت شبکه: یک گره بالا، سه گره پایین
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.8f * d
                cv.drawRoundRect(RectF(X(9f), Y(2f), X(15f), Y(8f)), 1.5f * k, 1.5f * k, p)
                for (x in floatArrayOf(2f, 9f, 16f)) cv.drawRoundRect(RectF(X(x), Y(16f), X(x + 6f), Y(22f)), 1.5f * k, 1.5f * k, p)
                cv.drawLine(X(12f), Y(8f), X(12f), Y(16f), p); cv.drawLine(X(5f), Y(12f), X(19f), Y(12f), p)
                cv.drawLine(X(5f), Y(12f), X(5f), Y(16f), p); cv.drawLine(X(19f), Y(12f), X(19f), Y(16f), p)
            }
            Glyph.WireGuard -> {   // ابر با خطوط سرعت
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                path.reset()
                path.moveTo(X(7f), Y(18f)); path.lineTo(X(18.5f), Y(18f))
                path.cubicTo(X(22f), Y(18f), X(23f), Y(12.5f), X(19f), Y(11.8f))
                path.cubicTo(X(18.5f), Y(7f), X(12.5f), Y(5f), X(10f), Y(9.5f))
                path.cubicTo(X(7.5f), Y(8.5f), X(5f), Y(10.5f), X(5.6f), Y(13f))
                cv.drawPath(path, p)
                cv.drawLine(X(1f), Y(14f), X(6f), Y(14f), p); cv.drawLine(X(2.5f), Y(18f), X(4.5f), Y(18f), p)
            }
            Glyph.Masque -> {   // نقاب
                p.style = Paint.Style.FILL
                path.reset()
                path.moveTo(X(1.5f), Y(8f)); path.cubicTo(X(6f), Y(6f), X(9f), Y(8f), X(12f), Y(9.5f))
                path.cubicTo(X(15f), Y(8f), X(18f), Y(6f), X(22.5f), Y(8f))
                path.cubicTo(X(23f), Y(14f), X(20f), Y(18f), X(16f), Y(17f))
                path.cubicTo(X(14f), Y(16.5f), X(13f), Y(14.5f), X(12f), Y(14.5f))
                path.cubicTo(X(11f), Y(14.5f), X(10f), Y(16.5f), X(8f), Y(17f))
                path.cubicTo(X(4f), Y(18f), X(1f), Y(14f), X(1.5f), Y(8f)); path.close()
                cv.drawPath(path, p)
                p.color = Neon.BG_TOP
                cv.drawOval(RectF(X(5f), Y(10f), X(10f), Y(13.2f)), p); cv.drawOval(RectF(X(14f), Y(10f), X(19f), Y(13.2f)), p)
            }
            Glyph.Gool -> {   // WARP در WARP: دو حلقهٔ تودرتو با هسته
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                cv.drawCircle(cx, cy, 10f * k, p); cv.drawCircle(cx, cy, 5.5f * k, p)
                p.style = Paint.Style.FILL; cv.drawCircle(cx, cy, 2f * k, p)
            }
            Glyph.Direct -> {   // پیکان مستقیم با موج شکستن بسته
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.1f * d
                cv.drawLine(X(2f), Y(12f), X(20f), Y(12f), p)
                cv.drawLine(X(14f), Y(6f), X(20.5f), Y(12f), p); cv.drawLine(X(14f), Y(18f), X(20.5f), Y(12f), p)
                cv.drawLine(X(6f), Y(8f), X(6f), Y(16f), p); cv.drawLine(X(10f), Y(9.5f), X(10f), Y(14.5f), p)
            }
            Glyph.Outline -> {   // کلید Outline: حلقه با دندانه
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                cv.drawCircle(X(8f), Y(12f), 5f * k, p)
                cv.drawLine(X(13f), Y(12f), X(22f), Y(12f), p)
                cv.drawLine(X(18f), Y(12f), X(18f), Y(16f), p); cv.drawLine(X(21.5f), Y(12f), X(21.5f), Y(15f), p)
            }
            Glyph.Free -> {   // 0.12.0 «کانفیگ رایگان»: بلیت با سوراخ‌های کناری و خط‌چین
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                path.reset()
                path.moveTo(X(2f), Y(6f)); path.lineTo(X(22f), Y(6f)); path.lineTo(X(22f), Y(10f))
                path.cubicTo(X(19.5f), Y(10f), X(19.5f), Y(14f), X(22f), Y(14f)); path.lineTo(X(22f), Y(18f)); path.lineTo(X(2f), Y(18f)); path.lineTo(X(2f), Y(14f))
                path.cubicTo(X(4.5f), Y(14f), X(4.5f), Y(10f), X(2f), Y(10f)); path.close()
                cv.drawPath(path, p)
                for (y in floatArrayOf(7.5f, 11f, 14.5f)) cv.drawLine(X(15f), Y(y), X(15f), Y(y + 1.8f), p)
            }
            Glyph.Bpb -> {   // 0.12.2 «کانفیگ‌های BPB»: ابر (کلادفلر) با یک خط پایین
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                path.reset()
                path.moveTo(X(6f), Y(17f)); path.cubicTo(X(1.5f), Y(17f), X(1.5f), Y(10.5f), X(6.5f), Y(10.5f))
                path.cubicTo(X(7f), Y(5f), X(15f), Y(4.5f), X(16.5f), Y(9f)); path.cubicTo(X(22.5f), Y(8.5f), X(23f), Y(17f), X(18f), Y(17f)); path.close()
                cv.drawPath(path, p)
                cv.drawLine(X(8f), Y(20.5f), X(16f), Y(20.5f), p)
            }
            Glyph.Hybrid -> {   // دوشاخه: یک مسیر که به دو مسیر تقسیم می‌شود
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                path.reset(); path.moveTo(X(2f), Y(12f)); path.lineTo(X(9f), Y(12f))
                path.cubicTo(X(13f), Y(12f), X(13f), Y(5f), X(20f), Y(5f))
                path.moveTo(X(9f), Y(12f)); path.cubicTo(X(13f), Y(12f), X(13f), Y(19f), X(20f), Y(19f))
                cv.drawPath(path, p)
                p.style = Paint.Style.FILL; cv.drawCircle(X(20.5f), Y(5f), 2.2f * k, p); cv.drawCircle(X(20.5f), Y(19f), 2.2f * k, p)
            }
            Glyph.Psiphon -> {   // دو حلقهٔ زنجیر
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.2f * d
                cv.save(); cv.rotate(-45f, cx, cy)
                cv.drawRoundRect(RectF(X(2f), Y(8.5f), X(14f), Y(15.5f)), 3.5f * k, 3.5f * k, p)
                cv.drawRoundRect(RectF(X(10f), Y(8.5f), X(22f), Y(15.5f)), 3.5f * k, 3.5f * k, p)
                cv.restore()
            }
        }
    }
}

/** آیکون کوچک داخل دایره برای کارت سرعت (فلش بالا = آپلود، پایین = دانلود). */
class ArrowBadge(c: Context, private val up: Boolean) : View(c) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val col = if (up) Color.rgb(232, 121, 249) else Neon.CYAN
        p.style = Paint.Style.FILL; p.color = Neon.alpha(col, 40); cv.drawCircle(w / 2, h / 2, minOf(w, h) / 2, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = 1.8f * d; p.color = col; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        val cx = w / 2; val cy = h / 2; val s = minOf(w, h) * 0.22f
        val dir = if (up) -1 else 1
        cv.drawLine(cx, cy - s * dir, cx, cy + s * dir * 0.9f, p)
        cv.drawLine(cx, cy + s * dir * 0.9f, cx - s * 0.7f, cy + s * dir * 0.2f, p)
        cv.drawLine(cx, cy + s * dir * 0.9f, cx + s * 0.7f, cy + s * dir * 0.2f, p)
    }
}

/** آیکون‌های نوار پایین. */
class NavIcon(c: Context, val kind: Int) : View(c) {
    companion object { const val HOME = 0; const val STATS = 1; const val SETTINGS = 2; const val PANELS = 3 }
    var active = false
        set(v) { if (field != v) { field = v; invalidate() } }
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()
    init { isClickable = true; isFocusable = true; contentDescription = when (kind) { HOME -> "tab home"; STATS -> "tab log"; PANELS -> "tab panels"; else -> "settings" } }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        if (active) {
            p.style = Paint.Style.FILL; p.color = Neon.alpha(Neon.CYAN, 34)
            val pw = 56 * d; val ph = 32 * d
            cv.drawRoundRect(RectF(w / 2 - pw / 2, h / 2 - ph / 2, w / 2 + pw / 2, h / 2 + ph / 2), ph / 2, ph / 2, p)
        }
        val col = if (active) Neon.SKY else Neon.DIM
        p.color = col; p.strokeWidth = 1.9f * d; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        val cx = w / 2; val cy = h / 2; val k = d
        when (kind) {
            HOME -> {
                p.style = Paint.Style.FILL
                path.reset()
                path.moveTo(cx, cy - 9 * k); path.lineTo(cx + 9 * k, cy - 1 * k); path.lineTo(cx + 7 * k, cy - 1 * k); path.lineTo(cx + 7 * k, cy + 8 * k)
                path.lineTo(cx + 2.5f * k, cy + 8 * k); path.lineTo(cx + 2.5f * k, cy + 2.5f * k); path.lineTo(cx - 2.5f * k, cy + 2.5f * k)
                path.lineTo(cx - 2.5f * k, cy + 8 * k); path.lineTo(cx - 7 * k, cy + 8 * k); path.lineTo(cx - 7 * k, cy - 1 * k); path.lineTo(cx - 9 * k, cy - 1 * k); path.close()
                cv.drawPath(path, p)
            }
            STATS -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.4f * d
                cv.drawLine(cx - 6 * k, cy + 7 * k, cx - 6 * k, cy + 1 * k, p)
                cv.drawLine(cx, cy + 7 * k, cx, cy - 7 * k, p)
                cv.drawLine(cx + 6 * k, cy + 7 * k, cx + 6 * k, cy - 2 * k, p)
            }
            PANELS -> {   // 0.12.2 «پنل‌ها»: چهار خانهٔ گرد
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                for (dx in floatArrayOf(-1f, 1f)) for (dy in floatArrayOf(-1f, 1f))
                    cv.drawRoundRect(RectF(cx + dx * 4.5f * k - 3.5f * k, cy + dy * 4.5f * k - 3.5f * k, cx + dx * 4.5f * k + 3.5f * k, cy + dy * 4.5f * k + 3.5f * k), 1.6f * k, 1.6f * k, p)
            }
            else -> {   // چرخ‌دنده
                p.style = Paint.Style.STROKE
                cv.drawCircle(cx, cy, 3 * k, p)
                for (i in 0 until 8) {
                    val a = Math.toRadians(i * 45.0)
                    cv.drawLine(cx + (6.2f * k * Math.cos(a)).toFloat(), cy + (6.2f * k * Math.sin(a)).toFloat(),
                        cx + (9f * k * Math.cos(a)).toFloat(), cy + (9f * k * Math.sin(a)).toFloat(), p)
                }
                cv.drawCircle(cx, cy, 6.2f * k, p)
            }
        }
    }
}
