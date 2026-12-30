package ime.eevee;

import android.graphics.Camera;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.view.View;

/** The text alongside each graphic carries its accessible reading. */
final class SensorPlots {
    private SensorPlots() {}

    @android.annotation.SuppressLint("ViewConstructor")
    static final class Attitude extends View {
        private final Skin skin;
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Camera projection = new Camera();
        private float x, y;
        private boolean live;

        Attitude(Page page) {
            super(page);
            skin = page.skin;
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        }

        void setTilt(float right, float down, boolean live) {
            x = right;
            y = down;
            this.live = live;
            invalidate();
        }

        @Override protected void onDraw(Canvas c) {
            super.onDraw(c);
            c.save();
            c.translate(getWidth() * .5f, getHeight() * .5f);
            float scale = Math.min(getWidth(), getHeight()) / 128f;
            c.scale(scale, scale);
            paint.setColor(0xA0FFFFFF);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(1.4f);
            c.drawCircle(0, 0, 46, paint);
            c.drawCircle(0, 0, 57, paint);
            for (int i = 0; i < 24; i++) {
                c.drawLine(0, -57, 0, i % 6 == 0 ? -48 : -54, paint);
                c.rotate(15);
            }
            paint.setStyle(Paint.Style.FILL);
            paint.setColor(skin.line);
            c.drawOval(-31 + x * 10, 42 - y * 4, 31 + x * 10, 51 - y * 4, paint);
            projection.save();
            projection.rotateX(48 * y);
            projection.rotateY(-48 * x);
            projection.applyToCanvas(c);
            projection.restore();
            paint.setColor(live ? skin.ink : skin.muted);
            c.drawRoundRect(-26, -45, 26, 46, 8, 8, paint);
            paint.setColor(live ? skin.accent : skin.border);
            c.drawRoundRect(-23, -42, 23, 42, 6, 6, paint);
            paint.setColor(0xBFFFFFFF);
            c.drawCircle(0, -37, 1.45f, paint);
            c.drawRoundRect(-8, 36, 8, 38, 1, 1, paint);
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(1f);
            paint.setColor(0x85FFFFFF);
            c.drawCircle(0, 0, 14, paint);
            c.drawLine(-19, 0, 19, 0, paint);
            c.drawLine(0, -28, 0, 28, paint);
            if (live) {
                paint.setStyle(Paint.Style.FILL);
                paint.setColor(skin.highlight);
                c.drawCircle(15 * x, 25 * y, 5, paint);
                paint.setColor(0xE6FFFFFF);
                c.drawCircle(15 * x - 1, 25 * y - 1, 1.9f, paint);
            }
            c.restore();
        }
    }

    @android.annotation.SuppressLint("ViewConstructor")
    static final class Trace extends View {
        private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Path trace = new Path();
        private final Skin skin;
        private final float density;
        private final float[] samples = new float[56];
        private int next, count;

        Trace(Page page) {
            super(page);
            skin = page.skin;
            density = getResources().getDisplayMetrics().density;
            setBackground(page.round(skin.wash, 8));
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            paint.setStrokeJoin(Paint.Join.ROUND);
        }

        void clear() {
            count = next = 0;
            java.util.Arrays.fill(samples, 0f);
            invalidate();
        }

        void push(float level) {
            samples[next] = level;
            next = (next + 1) % samples.length;
            count = Math.min(count + 1, samples.length);
            invalidate();
        }

        @Override protected void onDraw(Canvas c) {
            super.onDraw(c);
            float width = getWidth(), height = getHeight(), pad = 5 * density;
            paint.setColor(skin.line);
            paint.setStrokeWidth(density);
            c.drawLine(pad, height * .5f, width - pad, height * .5f, paint);
            if (count == 0) return;
            trace.rewind();
            float dx = (width - 2 * pad) / (samples.length - 1);
            float y = 0;
            for (int i = 0; i < count; i++) {
                int index = (samples.length + next - count + i) % samples.length;
                float x = width - pad - (count - i - 1) * dx;
                y = height - pad - samples[index] * (height - 2 * pad);
                if (i == 0) trace.moveTo(x, y);
                else trace.lineTo(x, y);
            }
            paint.setStyle(Paint.Style.STROKE);
            paint.setColor(skin.accent);
            paint.setStrokeWidth(density * 1.6f);
            c.drawPath(trace, paint);
            paint.setStyle(Paint.Style.FILL);
            c.drawCircle(width - pad, y, 2.8f * density, paint);
        }
    }
}
