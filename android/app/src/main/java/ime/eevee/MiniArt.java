package ime.eevee;

import android.animation.ValueAnimator;
import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.drawable.GradientDrawable;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;

/** Small offline scenes drawn in a local coordinate system. No WebView or external assets. */
@SuppressLint("ViewConstructor")
final class MiniArt extends View {
    private final String scene;
    private final int accent;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path path = new Path();
    private final long start = SystemClock.uptimeMillis();
    private long lastTap = -10_000;
    private float touch = .5f;
    private int level;
    private boolean visible;

    MiniArt(Context context, String scene, int accent) {
        super(context);
        this.scene = scene;
        this.accent = accent;
        int[] palette = switch (scene) {
            case "plant" -> new int[]{0xfffef4d7, 0xffd8efdc, 0xffa5d5c0};
            case "orbit" -> new int[]{0xff111532, accent, 0xff1a2041};
            default -> new int[]{0xff8be7df, 0xff298ea8, 0xff104a69};
        };
        GradientDrawable bg = new GradientDrawable(GradientDrawable.Orientation.TL_BR, palette);
        bg.setCornerRadius(13 * getResources().getDisplayMetrics().density);
        setBackground(bg);
        setClipToOutline(true);
        paint.setStrokeCap(Paint.Cap.ROUND);
    }

    void level(int n) {
        if (n == level) return;
        level = n;
        invalidate();
    }

    @Override public boolean dispatchTouchEvent(MotionEvent event) {
        if (event.getActionMasked() == MotionEvent.ACTION_DOWN)
            touch = Math.max(.12f, Math.min(.88f, event.getX() / Math.max(1, getWidth())));
        return super.dispatchTouchEvent(event);
    }

    void react() {
        lastTap = SystemClock.uptimeMillis();
        invalidate();
    }

    @Override public void onVisibilityAggregated(boolean shown) {
        super.onVisibilityAggregated(shown);
        visible = shown;
        if (shown) invalidate();
    }

    @Override protected void onDraw(Canvas c) {
        super.onDraw(c);
        if (getHeight() < 1 || getWidth() < 1) return;
        boolean animate = ValueAnimator.areAnimatorsEnabled();
        long now = SystemClock.uptimeMillis();
        float t = animate ? (now - start) / 1000f : 0;
        float age = animate ? (now - lastTap) / 1000f : 10;
        float scale = getHeight() / 144f;
        float w = getWidth() / scale;
        c.save();
        c.scale(scale, scale);
        switch (scene) {
            case "plant" -> plant(c, w, t, age);
            case "orbit" -> orbit(c, w, t, age);
            default -> fish(c, w, t, age);
        }
        c.restore();
        if (visible && animate) postInvalidateDelayed(age < 2 ? 32 : 58);
    }

    private static float sin(float a) { return (float) Math.sin(a); }
    private static float cos(float a) { return (float) Math.cos(a); }

    private void dot(Canvas c, float x, float y, float radius, int color) {
        paint.setColor(color);
        c.drawCircle(x, y, radius, paint);
    }

    private void oval(Canvas c, float x, float y, float rx, float ry, int color) {
        paint.setColor(color);
        c.drawOval(x - rx, y - ry, x + rx, y + ry, paint);
    }

    private void fish(Canvas c, float w, float t, float age) {
        // Refracted light and two layers of sea grass.
        for (int i = 0; i < 6; i++) {
            float left = w * (.22f * i + .06f + .035f * sin(t + i));
            path.rewind();
            path.moveTo(left, 0);
            path.lineTo(left + 18, 0);
            path.lineTo(left - 35, 144);
            path.lineTo(left - 92, 144);
            path.close();
            paint.setColor(0x12ffffff);
            c.drawPath(path, paint);
        }
        oval(c, .35f * w, 158, w * .85f, 31, 0xff12516c);
        oval(c, .85f * w, 158, w * .7f, 30, 0xff113952);
        for (int i = 0; i < 26; i++) {
            float x = w * ((i * 17 % 26) / 25f);
            float h = 17 + (i * 11 % 28) + 18 * cos(x / w * 6.28f);
            float bend = 6 * sin(x + 1.3f * t) + 3;
            path.rewind();
            path.moveTo(x, 145);
            path.quadTo(x - 9, 145 - h * .45f, x + bend, 145 - h);
            path.quadTo(x - 2, 145 - h * .5f, x + 8, 145);
            paint.setColor(i % 2 == 0 ? 0xff157877 : 0xff2ca294);
            c.drawPath(path, paint);
        }
        for (int i = 0; i < 13; i++) {
            float x = w * ((i * 7 % 13) + .5f) / 13 + 4 * sin(1.8f * t + i);
            float y = 132 - (i * 21 + t * (10 + i)) % 140;
            float r = 1.5f + i % 4;
            dot(c, x, y, r, 0x38ffffff);
            dot(c, x - r / 3, y - r / 3, r * .28f, 0xccffffff);
        }
        float food = touch * w;
        if (age < 1.45f) {
            for (int i = -2; i < 3; i++) dot(c, food + 6 * i + 3 * sin(i + t * 5),
                    age * 47 + i * i * 2, 2.2f, 0xffffdb8d);
        }
        for (int i = 0; i < 3; i++) {
            float phase = t * (.52f + i * .14f) + i * 2.6f;
            float x = w * (.5f + .36f * sin(phase));
            float y = 37 + i * 28 + 9 * sin(phase * 3f);
            float direction = cos(phase);
            if (age < 2.8f) {
                float approach = Math.max(0, Math.min(1, Math.min(age, 2.8f - age)));
                approach *= approach * (3 - 2 * approach);
                float side = food > x ? 1 : -1;
                x += (food - side * (12 + i * 10) - x) * approach;
                y += (30 + Math.min(1.45f, age) * 25 + 14 * (i - 1) - y) * approach;
                direction += (side - direction) * approach;
            }
            c.save();
            c.translate(x, y);
            float size = .72f + i * .17f + .025f * Math.min(5, Math.max(0, level));
            float facing = Math.copySign(Math.max(.26f, Math.min(1, 3 * Math.abs(direction))), direction);
            c.scale(size * facing, size);
            c.rotate(8 * cos(phase * 3));
            int body = i == 0 ? 0xfff58d84 : i == 1 ? 0xff88cfff : 0xffffb248;
            int fin = i == 0 ? 0xffe75856 : i == 1 ? 0xff4583c5 : 0xffef762d;
            float tail = 4 * sin(t * 7 + i);
            path.rewind();
            path.moveTo(-11, 0);
            path.quadTo(-19, -6, -28, -11 + tail);
            path.quadTo(-23, tail, -28, 11 + tail);
            path.quadTo(-18, 7, -11, 0);
            paint.setColor(fin);
            c.drawPath(path, paint);
            oval(c, -4, -8, 8, 5, fin);
            oval(c, 0, 0, 17, 10, body);
            oval(c, 1, 5, 13, 4.7f, 0x80fff6df);
            oval(c, -4, 0, 3, 10, 0xaafffff3);
            oval(c, -5, 3 + tail * .24f, 6, 3, fin);
            dot(c, 9, -2, 3.5f, 0xfffcfffb);
            dot(c, 10, -2, 2.2f, 0xff1b3446);
            dot(c, 10.5f, -2.7f, .75f, 0xffffffff);
            c.restore();
        }
    }

    private void plant(Canvas c, float w, float t, float age) {
        dot(c, .78f * w, 33, 32, 0x46fffaf1);
        dot(c, .78f * w, 33, 22, 0xffffdf96);
        oval(c, .16f * w, 143, .8f * w, 42, 0x76a5cab8);
        oval(c, .89f * w, 151, .78f * w, 41, 0xff8fc4ae);
        c.save();
        c.translate(w / 2, 98);
        oval(c, 0, 30, 50, 6, 0x32264d42);
        int growth = Math.min(8, Math.max(0, level));
        c.save();
        c.rotate(3 * sin(t * 1.4f) + (age < 1 ? 8 * sin(age * 13) * (1 - age) : 0));
        paint.setColor(0xff226a54);
        paint.setStrokeWidth(3);
        c.drawLine(0, 1, 0, -24 - growth * 6, paint);
        for (int i = 0; i < growth + 3; i++) {
            c.save();
            c.translate(0, -9 - i * 6);
            if (i % 2 == 1) c.scale(-1, 1);
            c.rotate(-24 - i * 2 + 4 * sin(t + i));
            float length = 29 - i * 1.2f;
            oval(c, length / 2, 0, length / 2 + 2, 7, i % 2 == 1 ? 0xff2e8860 : 0xff62af68);
            paint.setColor(0xffb2dd90);
            paint.setStrokeWidth(1);
            c.drawLine(0, 0, length - 4, 0, paint);
            c.restore();
        }
        if (growth >= 5) {
            c.translate(0, -24 - growth * 6);
            for (int i = 0; i < 6; i++) {
                dot(c, 0, -7, 5.5f, 0xfffc8a73);
                c.rotate(60);
            }
            dot(c, 0, 0, 5, 0xffffe288);
        }
        c.restore();
        paint.setColor(accent);
        c.drawRoundRect(-21, 0, 21, 30, 8, 8, paint);
        paint.setColor(Skin.tint(accent, 75));
        c.drawRoundRect(-25, -4, 25, 5, 3, 3, paint);
        dot(c, -7, 13, 1.8f, Color.WHITE);
        dot(c, 7, 13, 1.8f, Color.WHITE);
        c.drawArc(-4, 13, 4, 20, 0, 180, true, paint);
        if (age < 1) {
            for (int i = -3; i <= 3; i++)
                dot(c, i * 10, -100 + (30 * (i + 3) + age * 100) % 84, 2, 0xff53a6c7);
        }
        c.restore();
    }

    private void orbit(Canvas c, float w, float t, float age) {
        for (int i = 0; i < 38; i++)
            dot(c, (i * 127 % 41) * w / 41f, (i * 37) % 140, 1 + .5f * sin(t * 2 + i), 0x9afffffe);
        c.save();
        c.translate(w / 2, 72);
        c.rotate(-13);
        float size = Math.min(1, w / 264f);
        c.scale(size, size);
        paint.setStyle(Paint.Style.STROKE);
        paint.setStrokeWidth(1);
        for (int i = 1; i <= 3; i++) oval(c, 0, 0, 32 + i * 24, 13 + i * 12, 0x54dff7ff);
        if (age < 1.1f) dot(c, 0, 0, 28 + age * 80, 0x60ffffff);
        paint.setStyle(Paint.Style.FILL);
        dot(c, 0, 0, 33, 0x22ffbe72);
        dot(c, 0, 0, 26, 0x45ffbe72);
        dot(c, 0, 0, 21, 0xfffca84b);
        dot(c, -3, -3, 17, 0xffffdc82);
        int n = 3 + Math.min(3, Math.max(0, level));
        for (int i = 0; i < n; i++) {
            int ring = i % 3 + 1;
            float phase = t * 1.7f / ring + i * 2.8f + (age < 1.1f ? .5f * sin(age * 2.85f) : 0);
            float x = (32 + ring * 24) * sin(phase), y = (13 + ring * 12) * cos(phase);
            float r = 4 + ring * 1.4f;
            dot(c, x, y, r, ring == 1 ? 0xff75debc : ring == 2 ? 0xfff69990 : 0xff8cbaff);
            dot(c, x - r * .28f, y - r * .28f, r * .52f, 0x75ffffff);
        }
        c.restore();
    }
}
