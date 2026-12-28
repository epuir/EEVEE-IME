package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Outline;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.RectF;
import android.graphics.Shader;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewOutlineProvider;

import java.util.Random;

/** A local, touch-driven scene. No timers or drawing work while hidden or paused. */
// Created only in code, with a required scene index. XML inflation is not supported.
@SuppressLint("ViewConstructor")
public final class EffectView extends View {
    private static final int RAIN = 0, LIGHT = 1, STARS = 2, SNOW = 3;
    private static final int[] RAINBOW = {
            0xffff8992, 0xffffb26c, 0xffffed94, 0xff7ff7bd, 0xff7addff, 0xffaca3ff, 0xffff9bef};
    // Feet and height of each tree in the lantern clearing.
    private static final float[][] TREES = {
            {.10f, .57f, 33}, {.56f, .59f, 18}, {.72f, .63f, 30}, {.91f, .68f, 44},
            {.20f, .75f, 38}, {.62f, .80f, 43}, {.77f, .84f, 23}, {.40f, .90f, 27},
            {.07f, .95f, 51}, {.91f, .97f, 52}};

    private static final class Dot {
        float x, y, vx, vy, radius, age, life, density;
        int color;
    }

    private final int mode;
    private final Random random = new Random(873100);
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Path shape = new Path();
    private final RectF viewport = new RectF();
    private final RadialGradient halo = new RadialGradient(0, 0, 1,
            new int[]{0xffffe1a3, 0x80ffad52, 0x00ffae55}, new float[]{0, .34f, 1}, Shader.TileMode.CLAMP);
    private final Dot[] weather;
    private final Dot[] sparks;
    private final float[] depth = new float[129];
    private Bitmap sky;
    private float w, h, scale, x, y, aimX, aimY, seconds;
    private float speed = 1, water, wave, quiet, carry;
    private float intensity = 1, wind;
    private int weatherCount;
    private long frameTime;
    private int particle, hue;
    private boolean paused, visible, dragging;

    public EffectView(Context context, int effectIndex) {
        super(context);
        if (effectIndex < RAIN || effectIndex > SNOW) throw new IllegalArgumentException("effectIndex");
        mode = effectIndex;
        // Reserve the maximum once. Slider changes never rebuild a scene or allocate particles.
        weather = pool(mode == RAIN ? 220 : mode == SNOW ? 296 : 0);
        weatherCount = weather.length / 2;
        sparks = pool(mode == STARS ? 600 : mode == LIGHT ? 0 : 116);
        setClickable(true);
        setFocusable(true);
        setContentDescription(switch (mode) {
            case RAIN -> "拖动木槽接雨";
            case LIGHT -> "移动光球改变松树投影";
            case STARS -> "轻点绽放，拖动绘制彩色星轨";
            default -> "在积雪上滑动扫开雪层";
        });
        setOutlineProvider(new ViewOutlineProvider() {
            @Override public void getOutline(View v, Outline outline) {
                outline.setRoundRect(0, 0, v.getWidth(), v.getHeight(), 16 * getResources().getDisplayMetrics().density);
            }
        });
        setClipToOutline(true);
    }

    private static Dot[] pool(int size) {
        Dot[] points = new Dot[size];
        for (int i = 0; i < size; i++) points[i] = new Dot();
        return points;
    }

    public void setPaused(boolean value) {
        paused = value;
        if (paused) release();
        frameTime = 0;
        invalidate();
    }

    public void setSpeed(float multiplier) {
        if (Float.isFinite(multiplier)) speed = clamp(multiplier, .5f, 2);
    }

    public void setIntensity(float multiplier) {
        if (!Float.isFinite(multiplier)) return;
        intensity = clamp(multiplier, .5f, 2);
        weatherCount = Math.round(weather.length * .5f * intensity);
        invalidate();
    }

    public void setWind(float amount) {
        if (!Float.isFinite(amount)) return;
        wind = clamp(amount, -1, 1);
        invalidate();
    }

    @Override public void onVisibilityAggregated(boolean isVisible) {
        super.onVisibilityAggregated(isVisible);
        visible = isVisible;
        frameTime = 0;
        if (isVisible) invalidate();
        else release();
    }

    @Override protected void onDetachedFromWindow() {
        visible = false;
        frameTime = 0;
        release();
        super.onDetachedFromWindow();
    }

    @Override protected void onSizeChanged(int width, int height, int oldWidth, int oldHeight) {
        super.onSizeChanged(width, height, oldWidth, oldHeight);
        if (width == 0 || height == 0) {
            sky = null;
            return;
        }
        scale = Math.max(Math.min(width / 320f, height / 200f), Math.max(width, height) / 1280f);
        w = width / scale;
        h = height / scale;
        viewport.set(0, 0, w, h);
        sky = EffectLandscape.create(mode, w, h, scale);
        x = aimX = w * (mode == LIGHT ? .39f : .5f);
        y = aimY = h * (mode == RAIN ? .8f : mode == LIGHT ? .55f : .4f);
        for (Dot dot : weather) {
            reset(dot);
            dot.y = random.nextFloat() * h;
        }
        for (Dot dot : sparks) dot.life = 0;
        for (int i = 0; i < depth.length; ++i) {
            depth[i] = h * (.15f + .028f * sin(i * .13f)) + random.nextFloat() * 1.8f;
        }
        water = .28f;
        if (mode == STARS) {
            burst(x, y);
            // The very first frame can be a paused preview. Show an open burst already.
            for (Dot dot : sparks) {
                if (dot.life == 0) continue;
                dot.age = .4f;
                dot.x += dot.vx * dot.age;
                dot.y += dot.vy * dot.age + 27.5f * dot.age * dot.age;
                dot.vy += 55 * dot.age;
            }
        }
        frameTime = 0;
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        if (sky == null) return;
        if (visible && !paused) {
            long now = getDrawingTime();
            float dt = frameTime == 0 ? 0 : clamp((now - frameTime) * .001f, 0, .05f) * speed;
            frameTime = now;
            // Small substeps keep impacts stable at 2x and after a slow frame.
            while (dt > 0) {
                float step = Math.min(dt, 1f / 60);
                advance(step);
                dt -= step;
            }
            postInvalidateOnAnimation();
        }
        int saved = canvas.save();
        canvas.scale(scale, scale);
        paint.setColor(0xffffffff);
        canvas.drawBitmap(sky, null, viewport, paint);
        switch (mode) {
            case RAIN -> drawRain(canvas);
            case LIGHT -> drawLantern(canvas);
            case STARS -> glow(canvas, x, y, 22, 133);
            case SNOW -> drawSnow(canvas);
        }
        // Use age-relative drift so the frozen preview also responds to the wind slider.
        float drift = wind * (mode == STARS ? 78 : 26);
        for (Dot dot : sparks) {
            if (dot.life <= dot.age || dot.density >= intensity) continue;
            float sx = dot.x + drift * dot.age;
            float fade = 1 - dot.age / dot.life;
            float r = dot.radius * (.25f + .75f * fade);
            paint.setColor(dot.color);
            if (mode == STARS) {
                paint.setAlpha((int) (35 * fade));
                canvas.drawCircle(sx, dot.y, r * 3, paint);
                paint.setAlpha((int) (150 * fade));
                paint.setStrokeWidth(r);
                canvas.drawLine(sx, dot.y, sx - (dot.vx + drift) * .035f, dot.y - dot.vy * .035f, paint);
            }
            paint.setAlpha((int) (255 * fade));
            canvas.drawCircle(sx, dot.y, r, paint);
        }
        canvas.restoreToCount(saved);
    }

    private void advance(float dt) {
        seconds += dt;
        quiet += dt;
        if (mode == STARS && !dragging && quiet > 1) {
            aimX = w * (.5f + .34f * sin(seconds * .96f));
            aimY = h * (.44f + .19f * sin(seconds * 1.92f));
        }
        float dx = (aimX - x) * Math.min(1, dt * 17);
        float dy = (aimY - y) * Math.min(1, dt * 17);
        x += dx;
        y += dy;
        if (mode == LIGHT) return;
        if (mode == STARS) {
            float length = (float) Math.hypot(dx, dy);
            // Emit at 2x and use a stable density threshold to reveal the same particles on pause.
            carry += dt * 98 + length * .96f;
            int count = Math.min(64, (int) carry);
            carry -= (int) carry;
            for (int i = 0; i < count; i++) {
                float mix = (float) i / count;
                spark(x - dx * mix, y - dy * mix, random.nextFloat() * 48 - 24,
                        random.nextFloat() * 43 - 25, RAINBOW[hue / 14]);
                hue = (hue + 1) % (RAINBOW.length * 14);
            }
        } else if (mode == SNOW) {
            flakes(dt);
        } else {
            drops(dt);
        }
        for (Dot dot : sparks) {
            if (dot.life <= dot.age) continue;
            dot.age += dt;
            dot.x += dot.vx * dt;
            dot.y += dot.vy * dt;
            dot.vy += (mode == STARS ? 55 : 226) * dt;
            dot.vx *= 1 - dt * .65f;
        }
    }

    private void reset(Dot dot) {
        dot.x = random.nextFloat() * w;
        dot.y = -random.nextFloat() * 12;
        dot.radius = .45f + random.nextFloat() * (mode == SNOW ? 1.55f : .85f);
        dot.vy = (mode == SNOW ? 9 : 111) * (1 + dot.radius) * h / 200f;
        dot.vx = random.nextFloat() * 6 - 3;
    }

    private void spark(float sx, float sy, float vx, float vy, int color) {
        Dot dot = sparks[particle];
        particle = (particle + 1) % sparks.length;
        dot.x = sx;
        dot.y = sy;
        dot.vx = vx;
        dot.vy = vy;
        dot.radius = .65f + random.nextFloat() * (mode == RAIN ? .75f : 1.75f);
        dot.color = color;
        dot.age = 0;
        dot.density = mode == STARS ? random.nextFloat() * 2 : 0;
        dot.life = (mode == STARS ? 1.2f : .48f) * (.55f + random.nextFloat() * .65f);
    }

    private void drops(float dt) {
        wave *= 1 - 3 * dt;
        water = Math.max(0, water - dt * .07f);
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            float prev = dot.y;
            dot.x = (dot.x + wind * dot.vy * .92f * dt + w) % w;
            dot.y += dot.vy * dt;
            float level = y - water * 9;
            if (prev <= level && dot.y >= level && Math.abs(dot.x - x) < 44) {
                water = Math.min(1, water + .012f * dot.radius);
                wave = 1;
                for (int i = 0; i < 3; i++) {
                    spark(dot.x, level, random.nextFloat() * 72 - 36, -15 - random.nextFloat() * 43, 0xffbef3ff);
                }
                if (water >= 1) {
                    float side = random.nextBoolean() ? -1 : 1;
                    spark(x + side * 46, y - 7, side * 18, -7, 0xff68d9fc);
                }
                reset(dot);
            } else if (dot.y >= h) {
                reset(dot);
            }
        }
    }

    private void drawRain(Canvas c) {
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            paint.setColor(dot.radius > .95f ? 0xb8b9e5ff : 0x73a8cbef);
            paint.setStrokeWidth(dot.radius * .7f);
            c.drawLine(dot.x, dot.y, dot.x - wind * .92f * 7 * dot.radius, dot.y - 7 * dot.radius, paint);
        }
        rect(c, x - 46, y + 3, x + 46, y + 10, 3, 0x55101b32);
        rect(c, x - 46, y - 10, x + 46, y + 3, 2, 0x9124415c);
        shape.rewind();
        shape.moveTo(x - 45, y + 1);
        for (float u = -45; u <= 45; u += 3) {
            shape.lineTo(x + u, y - water * 9 + wave * sin(u * .25f + seconds * 12));
        }
        shape.lineTo(x + 45, y + 1);
        paint.setColor(0xff48b7db);
        c.drawPath(shape, paint);
        for (int i = -1; i <= 1; i += 2) {
            float post = x + i * 46;
            rect(c, post - 2, y - 12, post + 2, y, 1, 0xffd89251);
            glow(c, post, y - 12, 10, 135);
            circle(c, post, y - 12, 1.8f, 0xffffe3a7);
        }
        rect(c, x - 51, y, x + 51, y + 7, 2, 0xffa25e3c);
        rect(c, x - 51, y, x + 51, y + 3, 2, 0xffffc67f);
        rect(c, x - 8, y + 3, x + 8, y + 5, 1, 0xfff1ad73);
    }

    private void drawLantern(Canvas c) {
        float reach = (float) Math.sqrt(intensity);
        glow(c, x, y, 125 * reach, (int) Math.min(255, 200 * intensity));
        // Project onto the clearing only, keeping distant mountains above the treeline lit.
        int saved = c.save();
        c.clipRect(0, h * .46f, w, h);
        for (float[] tree : TREES) {
            float bx = w * tree[0], by = h * tree[1];
            float dx = bx - x, dy = by - y;
            float distance = Math.max(1, (float) Math.hypot(dx, dy));
            float ratio = Math.min(2.5f, tree[2] / 24f);
            float nx = -dy / distance * 3, ny = dx / distance * 3;
            float tipX = bx + dx * ratio, tipY = by + dy * ratio;
            shape.rewind();
            shape.moveTo(bx + nx, by + ny);
            shape.lineTo(tipX + nx * 2.8f, tipY + ny * 2.8f);
            shape.lineTo(tipX + dx * .18f, tipY + dy * .18f);
            shape.lineTo(tipX - nx * 2.8f, tipY - ny * 2.8f);
            shape.lineTo(bx - nx, by - ny);
            paint.setColor(0xff090d25);
            paint.setAlpha((int) clamp(162 * reach - distance, 16, 180));
            c.drawPath(shape, paint);
        }
        c.restoreToCount(saved);
        for (float[] tree : TREES) {
            float bx = w * tree[0], by = h * tree[1];
            float d = (float) Math.hypot(x - bx, y - by);
            EffectLandscape.pine(c, paint, shape, bx, by, tree[2], 0xff111f39, d < 65 * reach ? 0xffad7358 : 0xff394c72);
        }
        float pulse = sin(seconds * 3.5f);
        glow(c, x, y, (30 + pulse * 2) * reach, (int) Math.min(255, 255 * reach));
        circle(c, x, y, 10 + pulse, 0x65ffd899);
        circle(c, x, y, 6, 0xffffd676);
        circle(c, x - 1, y - 1, 4, 0xfffff3cd);
        for (int i = 0; i < 8; ++i) {
            float phase = seconds * .9f + i * 2.7f;
            circle(c, x + (16 + i) * sin(phase), y + 14 * sin(phase + 1.57f), .8f, 0xffffde8b);
        }
    }

    private void burst(float sx, float sy) {
        for (int i = 0; i < 128; ++i) {
            float angle = i * 2.4f;
            float velocity = 20 + random.nextFloat() * 97;
            spark(sx, sy, sin(angle) * velocity, sin(angle + 1.57f) * velocity - 12, RAINBOW[i % RAINBOW.length]);
        }
    }

    private void flakes(float dt) {
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            float drift = wind * (35 + dot.vx + 5 * sin(seconds + dot.radius * 6));
            dot.x = (dot.x + drift * dt + w) % w;
            dot.y += dot.vy * dt;
            int slot = Math.min(depth.length - 1, (int) (dot.x / w * depth.length));
            if (dot.y >= h - depth[slot]) {
                depth[slot] = Math.min(.235f * h, depth[slot] + dot.radius * 2.6f);
                reset(dot);
            }
        }
        // Let steep snowbanks settle into the hollow left by a finger.
        for (int i = 1; i < depth.length; i++) {
            float flow = (depth[i] - depth[i - 1]) * dt * 3;
            depth[i - 1] += flow;
            depth[i] -= flow;
        }
    }

    private void sweep(float sx, float sy) {
        for (int i = 0; i < depth.length; i++) {
            float px = w * i / (depth.length - 1);
            float dx = px - sx;
            if (Math.abs(dx) > 23 || sy + 18 < h - depth[i]) continue;
            float cleared = 1 - dx * dx / (23 * 23);
            if (depth[i] > 1 && random.nextBoolean()) {
                spark(px, h - depth[i], dx * 2.4f, -32 - random.nextFloat() * 42, 0xffedf6ff);
            }
            depth[i] *= 1 - cleared;
        }
    }

    private void drawSnow(Canvas c) {
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            if (wind != 0) {
                paint.setStrokeWidth(dot.radius);
                paint.setColor(0x74cde4ff);
                c.drawLine(dot.x, dot.y, dot.x - wind * 6, dot.y - 3 * Math.abs(wind), paint);
            }
            circle(c, dot.x, dot.y, dot.radius, dot.radius < 1.25f ? 0x9edceeff : 0xfff3f6ff);
        }
        for (int layer = 0; layer < 2; layer++) {
            shape.rewind();
            shape.moveTo(0, h);
            for (int i = 0; i < depth.length; i++) {
                float offset = layer == 0 ? 0 : Math.min(depth[i], 5 + 2 * sin(i * .13f));
                shape.lineTo(w * i / (depth.length - 1), h - depth[i] + offset);
            }
            shape.lineTo(w, h);
            paint.setColor(layer == 0 ? 0xfff4f8ff : 0xffccdffa);
            c.drawPath(shape, paint);
        }
    }

    private void glow(Canvas c, float cx, float cy, float r, int alpha) {
        int saved = c.save();
        c.translate(cx, cy);
        c.scale(r, r);
        paint.setAlpha(alpha);
        paint.setShader(halo);
        c.drawCircle(0, 0, 1, paint);
        paint.setShader(null);
        c.restoreToCount(saved);
    }

    private void circle(Canvas c, float cx, float cy, float radius, int color) {
        paint.setColor(color);
        c.drawCircle(cx, cy, radius, paint);
    }

    private void rect(Canvas c, float l, float t, float r, float b, float corner, int color) {
        paint.setColor(color);
        c.drawRoundRect(l, t, r, b, corner, corner, paint);
    }

    private void target(float px, float py, boolean tap) {
        quiet = 0;
        if (mode == SNOW) {
            int steps = tap ? 1 : Math.max(1, (int) (Math.hypot(aimX - px, aimY - py) / 6));
            for (int i = 1; i <= steps; i++) {
                sweep(aimX + (px - aimX) * i / steps, aimY + (py - aimY) * i / steps);
            }
        }
        aimX = mode == RAIN ? clamp(px, 52, w - 52) : px;
        aimY = mode == RAIN ? clamp(py, h * .3f, h - 12) : py;
        if (mode == STARS && tap) {
            x = aimX;
            y = aimY;
            burst(x, y);
        }
        invalidate();
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        if (paused || sky == null || !isEnabled()) return false;
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) {
            dragging = true;
            if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(true);
        } else if (action == MotionEvent.ACTION_CANCEL) {
            release();
            return true;
        }
        if (!dragging) return false;
        target(clamp(event.getX() / scale, 0, w), clamp(event.getY() / scale, 0, h),
                action == MotionEvent.ACTION_DOWN);
        if (action == MotionEvent.ACTION_UP) {
            performClick();
            release();
        }
        return true;
    }

    @Override public boolean performClick() {
        super.performClick();
        if (!dragging && !paused && sky != null) {
            target(w * (aimX < w * .5f ? .65f : .35f), h * (mode == SNOW ? .94f : .62f), true);
        }
        return true;
    }

    private void release() {
        if (dragging && getParent() != null) getParent().requestDisallowInterceptTouchEvent(false);
        dragging = false;
    }

    private static float clamp(float value, float min, float max) {
        return Math.max(min, Math.min(value, max));
    }

    private static float sin(float x) {
        return (float) Math.sin(x);
    }
}
