package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.LinearGradient;
import android.graphics.Outline;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RadialGradient;
import android.graphics.RectF;
import android.graphics.Shader;
import android.os.Build;
import android.os.PowerManager;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewOutlineProvider;
import android.view.WindowInsets;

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
    private final EffectPainter painter;
    private float elapsed;
    private final boolean overlay, wallpaper, local;
    private final float trayScale;
    private final Runnable nextFrame = this::invalidate;
    private final PowerManager power;
    private boolean conserving;
    private long checkPowerAt;
    private int insetLeft, insetTop, insetRight, insetBottom;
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
    private int weatherCount, surfaceWidth, surfaceHeight;
    private float flash;
    private long frameTime = -1;
    private int particle, hue;
    private boolean paused, visible, dragging, limitIdleFrames;

    public EffectView(Context context, int effectIndex) {
        this(context, effectIndex, false);
    }

    public EffectView(Context context, int effectIndex, boolean overlay) {
        this(context, effectIndex, overlay, false);
    }

    public static EffectView wallpaper(Context context, int index) {
        return new EffectView(context, index, false, true);
    }

    private EffectView(Context context, int effectIndex, boolean overlay, boolean wallpaper) {
        this(context, effectIndex, overlay, wallpaper, null, false);
    }

    // Both the terminal and the standalone player supply a scene, never a task store.
    interface Scene {
        int sample();
        EffectProgram program();
        String hint();
    }

    EffectView(Context context, Scene task, boolean overlay, boolean wallpaper) {
        this(context, task.sample(), overlay, wallpaper, task.program(), false);
        if (!overlay && !wallpaper && task.program() != null) setContentDescription(task.hint());
    }

    static EffectView local(Context context, Scene task) {
        return new EffectView(context, task.sample(), true, false, task.program(), true);
    }

    private EffectView(Context context, int effectIndex, boolean overlay, boolean wallpaper,
                       EffectProgram design, boolean local) {
        super(context);
        power = context.getSystemService(PowerManager.class);
        this.overlay = overlay;
        this.wallpaper = wallpaper;
        this.local = local;
        trayScale = overlay ? .68f : 1;
        if (design == null && (effectIndex < RAIN || effectIndex > SNOW)) throw new IllegalArgumentException("effectIndex");
        painter = design == null ? null : new EffectPainter(design, overlay, wallpaper, local);
        mode = effectIndex;
        // Reserve the maximum once. Slider changes never rebuild a scene or allocate particles.
        int maxWeather = mode == RAIN ? 220 : mode == SNOW ? 296 : 0;
        weather = pool(maxWeather);
        weatherCount = weather.length / 2;
        sparks = pool(mode == STARS ? 600 : mode == LIGHT || painter != null ? 0 : 116);
        if (overlay || wallpaper) {
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
            setFocusable(false);
            setClickable(false);
            return;
        }
        setClickable(true);
        setFocusable(true);
        if (design == null) setContentDescription(switch (mode) {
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

    void limitIdleFrames() { limitIdleFrames = true; }

    public void setPaused(boolean value) {
        paused = value;
        if (paused) {
            removeCallbacks(nextFrame);
            release();
        }
        frameTime = -1;
        if (!wallpaper) invalidate();
    }

    public void setSpeed(float multiplier) {
        if (Float.isFinite(multiplier)) speed = clamp(multiplier, .5f, 2);
    }

    public void setIntensity(float multiplier) {
        if (!Float.isFinite(multiplier)) return;
        intensity = clamp(multiplier, .5f, 2);
        weatherCount = Math.round(weather.length * .5f * intensity);
        if (!wallpaper) invalidate();
    }

    public void setWind(float amount) {
        if (!Float.isFinite(amount)) return;
        wind = clamp(amount, -1, 1);
        if (!wallpaper) invalidate();
    }

    @Override public void onVisibilityAggregated(boolean isVisible) {
        super.onVisibilityAggregated(isVisible);
        visible = isVisible;
        frameTime = -1;
        if (isVisible) invalidate();
        else {
            removeCallbacks(nextFrame);
            release();
        }
    }

    @Override protected void onDetachedFromWindow() {
        visible = false;
        frameTime = -1;
        removeCallbacks(nextFrame);
        release();
        super.onDetachedFromWindow();
    }

    @SuppressWarnings("deprecation") // Android 8–10 expose only the legacy system-window accessors.
    @Override public WindowInsets onApplyWindowInsets(WindowInsets insets) {
        if (!overlay || local) return super.onApplyWindowInsets(insets);
        int left, top, right, bottom;
        if (Build.VERSION.SDK_INT >= 30) {
            android.graphics.Insets bars = insets.getInsetsIgnoringVisibility(
                    WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            left = bars.left;
            top = bars.top;
            right = bars.right;
            bottom = bars.bottom;
        } else {
            left = insets.getSystemWindowInsetLeft();
            top = insets.getSystemWindowInsetTop();
            right = insets.getSystemWindowInsetRight();
            bottom = insets.getSystemWindowInsetBottom();
        }
        if (left != insetLeft || top != insetTop || right != insetRight || bottom != insetBottom) {
            insetLeft = left;
            insetTop = top;
            insetRight = right;
            insetBottom = bottom;
            resize(getWidth(), getHeight());
            invalidate();
        }
        return insets;
    }

    @Override protected void onSizeChanged(int width, int height, int oldWidth, int oldHeight) {
        super.onSizeChanged(width, height, oldWidth, oldHeight);
        resize(width, height);
    }

    private void resize(int width, int height) {
        width -= insetLeft + insetRight;
        height -= insetTop + insetBottom;
        if (width <= 0 || height <= 0) {
            sky = null;
            scale = 0;
            return;
        }
        scale = Math.max(Math.min(width / 320f, height / 200f), Math.max(width, height) / 1280f);
        w = width / scale;
        h = height / scale;
        viewport.set(0, 0, w, h);
        if (painter != null) {
            painter.resize(w, h);
            frameTime = -1;
            elapsed = 0;
            release();
            return;
        }
        sky = overlay ? null : EffectLandscape.create(mode, w, h, scale);
        if (wallpaper) {
            finishWallpaper();
            dragging = false;
            quiet = 2;
            flash = 0;
        }
        x = aimX = w * (mode == LIGHT ? .39f : .5f);
        y = aimY = h * (mode == RAIN ? .8f : mode == LIGHT ? .55f : .4f);
        if (overlay || wallpaper) {
            floatAt(seconds);
            x = aimX;
            y = aimY;
        }
        for (Dot dot : weather) {
            reset(dot);
            dot.y = random.nextFloat() * h;
        }
        for (Dot dot : sparks) dot.life = 0;
        for (int i = 0; i < depth.length; ++i) {
            depth[i] = overlay || wallpaper
                    ? snowLimit() * (.64f + .14f * sin(i * .2f) + .1f * random.nextFloat())
                    : h * (.15f + .028f * sin(i * .13f)) + random.nextFloat() * 1.8f;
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
        frameTime = -1;
    }

    /** Add a distant cabin for the two open vistas and keep icon areas calm. Cached with the sky. */
    private void finishWallpaper() {
        Canvas c = new Canvas(sky);
        c.scale(sky.getWidth() / w, sky.getHeight() / h);
        paint.setColor(0xffffffff);
        if (mode == LIGHT || mode == STARS) {
            float bx = w * (mode == LIGHT ? .31f : .24f);
            float by = h * (mode == LIGHT ? .46f : .83f);
            rect(c, bx - 13, by - 14, bx + 12, by, 1, 0xff453550);
            rect(c, bx + 5, by - 22, bx + 8, by - 12, .4f, 0xff342d4c);
            shape.rewind();
            shape.moveTo(bx - 17, by - 12);
            shape.lineTo(bx - 3, by - 22);
            shape.lineTo(bx + 6, by - 21);
            shape.lineTo(bx + 16, by - 12);
            paint.setColor(0xff1a1b35);
            c.drawPath(shape, paint);
            paint.setStrokeWidth(1);
            paint.setColor(0xffacbddf);
            c.drawLine(bx - 17, by - 12, bx - 3, by - 22, paint);
            c.drawLine(bx - 3, by - 22, bx + 6, by - 21, paint);
            for (int j = -1; j <= 1; ++j) {
                float wx = bx + 7 * j;
                glow(c, wx, by - 6, 10, 153);
                rect(c, wx - 1.6f, by - 8.8f, wx + 1.6f, by - 4, .4f, 0xffffd489);
            }
            EffectLandscape.pine(c, paint, shape, bx + 20, by, 32, 0xff111f38, 0xff354968);
            EffectLandscape.pine(c, paint, shape, bx - 24, by, 23, 0xff111f38, 0xff354968);
        }
        paint.setShader(new LinearGradient(0, 0, 0, h,
                new int[]{0x5512142f, 0x0012142f, 0x0012142f, 0x8212142f},
                new float[]{0, .18f, .78f, 1}, Shader.TileMode.CLAMP));
        c.drawRect(viewport, paint);
        paint.setShader(null);
        sky.setHasAlpha(false);
    }

    @Override protected void onDraw(Canvas canvas) {
        super.onDraw(canvas);
        if (scale == 0) return;
        boolean playing = visible && !paused && !wallpaper;
        long now = getDrawingTime();
        if (playing) stepFrame(now);
        render(canvas, true);
        if (playing) {
            if ((overlay || limitIdleFrames) && !dragging) {
                if (now >= checkPowerAt) {
                    // Continuous software redraws can starve window attach/idle work on the emulator.
                    conserving = power != null && power.isPowerSaveMode()
                            || "ranchu".equals(android.os.Build.HARDWARE) || "goldfish".equals(android.os.Build.HARDWARE);
                    checkPowerAt = now + 2000;
                }
                removeCallbacks(nextFrame);
                if (painter != null && !painter.needsFrame()) frameTime = -1;
                else if (conserving) postOnAnimationDelayed(nextFrame, 26);
                else postOnAnimation(nextFrame);
            } else {
                postInvalidateOnAnimation();
            }
        }
    }

    // The Engine owns frame scheduling. No attachment, measure/layout or View invalidation is needed.
    public void drawWallpaper(Canvas canvas, int width, int height, long uptimeMs, boolean animate) {
        if (!wallpaper || width <= 0 || height <= 0) return;
        if (surfaceWidth != width || surfaceHeight != height) {
            surfaceWidth = width;
            surfaceHeight = height;
            resize(width, height);
        }
        if (animate && !paused) {
            stepFrame(uptimeMs);
        } else {
            frameTime = -1;
            release();
        }
        render(canvas, animate);
        if (!needsWallpaperFrame()) frameTime = -1;
    }

    boolean needsWallpaperFrame() { return painter == null || painter.needsFrame(); }

    private void stepFrame(long now) {
        float dt = frameTime < 0 ? 0 : clamp((now - frameTime) * .001f, 0, .05f) * speed;
        frameTime = now;
        if (painter != null) {
            elapsed = dt;
            return;
        }
        // Small substeps keep impacts stable at 2x and after a slow frame.
        while (dt > 0) {
            float step = Math.min(dt, 1f / 60);
            advance(step);
            dt -= step;
        }
    }

    private void render(Canvas canvas, boolean subjects) {
        int saved = canvas.save();
        if (overlay) {
            canvas.clipRect(insetLeft, insetTop, getWidth() - insetRight, getHeight() - insetBottom);
            canvas.translate(insetLeft, insetTop);
        }
        canvas.scale(scale, scale);
        if (painter != null) {
            if (subjects) painter.draw(canvas, elapsed, intensity, wind);
            else painter.background(canvas);
            elapsed = 0;
            canvas.restoreToCount(saved);
            return;
        }
        paint.setColor(0xffffffff);
        if (sky != null) canvas.drawBitmap(sky, null, viewport, paint);
        if (!subjects) {
            canvas.restoreToCount(saved);
            return;
        }
        switch (mode) {
            case RAIN -> drawRain(canvas);
            case LIGHT -> {
                if (overlay) drawFireflies(canvas);
                else drawLantern(canvas);
                if (flash > 0) drawFlare(canvas);
            }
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
        flash = Math.max(0, flash - dt * 1.8f);
        boolean automatic = (local || wallpaper) ? !dragging && quiet > .65f : overlay;
        if (automatic) {
            floatAt(seconds);
        } else if (mode == STARS && !wallpaper && !dragging && quiet > 1) {
            aimX = w * (.5f + .34f * sin(seconds * .96f));
            aimY = h * (.44f + .19f * sin(seconds * 1.92f));
        }
        // Ease back into the autonomous path after the finger lifts.
        float response = (wallpaper || local) && automatic ? 3.5f : 17;
        float dx = (aimX - x) * Math.min(1, dt * response);
        float dy = (aimY - y) * Math.min(1, dt * response);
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
            // A passing gust clears a narrow moving strip, allowing a new bank to form between sweeps.
            if (automatic && seconds % 12 < 4.5f) sweep(gustPosition(), h);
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

    private float gustPosition() {
        float phase = seconds % 12 / 4.5f;
        if (phase >= 1) return w * (.5f + .31f * sin(seconds * .77f));
        float progress = phase * phase * (3 - 2 * phase);
        if (wind < 0) progress = 1 - progress;
        return progress * (w + 48) - 24;
    }

    // Bounded, incommensurate paths keep the moving subjects away from system bars and screen edges.
    private void floatAt(float t) {
        switch (mode) {
            case RAIN -> {
                aimX = w * (.5f + .31f * sin(t * .59f));
                aimY = h * (.81f + .038f * sin(t * .83f));
            }
            case LIGHT -> {
                aimX = w * (.49f + .29f * sin(t * .43f) + .048f * sin(t * .91f));
                aimY = h * (.46f + .23f * sin(t * .31f + .45f));
            }
            case STARS -> {
                aimX = w * (.5f + .32f * sin(t * .61f));
                aimY = h * (.44f + .17f * sin(t * .87f) + .06f * sin(t * .43f));
            }
        }
    }

    private void drawFireflies(Canvas c) {
        float reach = (float) Math.sqrt(intensity);
        float pulse = sin(seconds * 2.3f);
        glow(c, x, y, (52 + pulse * 4) * reach, Math.round(135 * reach));
        glow(c, x, y, (16 - pulse) * reach, Math.round(175 * reach));
        circle(c, x, y, 4.2f + .35f * pulse, 0xffeaa244);
        circle(c, x - .4f, y - .4f, 3.2f + .3f * pulse, 0xfffff6cf);
        for (int i = 0; i < 22; i++) {
            float phase = i * 2.4f + seconds * (.32f + .05f * (i % 6));
            float orbit = 13 + i * 2.1f;
            float sx = x + orbit * sin(phase);
            float sy = y + .7f * orbit * sin(phase + 1.57f) + 5 * sin(phase * 2.1f);
            float shine = .64f + .36f * sin(phase * 3.7f);
            float size = (.55f + shine) * reach;
            glow(c, sx, sy, size * 5, (int) (shine * 166));
            circle(c, sx, sy, size, 0xffffbd50);
            if (i % 4 == 0) {
                paint.setStrokeWidth(size * .65f);
                paint.setColor(0xffffdc8b);
                c.drawLine(sx - 2 * size, sy, sx + 2 * size, sy, paint);
                c.drawLine(sx, sy - 3 * size, sx, sy + 3 * size, paint);
            }
            circle(c, sx, sy, .64f * size, 0xfffffbe6);
        }
    }

    private void reset(Dot dot) {
        dot.x = random.nextFloat() * w;
        dot.y = -random.nextFloat() * 12;
        dot.radius = .45f + random.nextFloat() * (mode == SNOW ? 1.55f : .85f);
        dot.vy = (mode == SNOW ? 9 : 111) * (1 + dot.radius) * h / 200f;
        if (overlay || wallpaper) dot.vy *= mode == RAIN ? .63f : .8f;
        dot.vx = random.nextFloat() * 6 - 3;
    }

    private Dot spark(float sx, float sy, float vx, float vy, int color) {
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
        return dot;
    }

    private void drops(float dt) {
        wave *= 1 - 3 * dt;
        water = Math.max(0, water - dt * .07f);
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            float prev = dot.y;
            dot.x = (dot.x + wind * dot.vy * .92f * dt + w) % w;
            dot.y += dot.vy * dt;
            float level = y - water * 9 * trayScale;
            if (prev <= level && dot.y >= level && Math.abs(dot.x - x) < 44 * trayScale) {
                water = Math.min(1, water + .012f * dot.radius);
                wave = Math.max(1, wave);
                for (int i = 0; i < 3; i++) {
                    spark(dot.x, level, random.nextFloat() * 72 - 36, -15 - random.nextFloat() * 43, 0xffbef3ff);
                }
                if (water >= 1) {
                    float side = random.nextBoolean() ? -1 : 1;
                    spark(x + side * 46 * trayScale, y - 7 * trayScale, side * 18, -7, 0xff68d9fc);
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
            paint.setColor(overlay ? (dot.radius > .95f ? 0xef55b5ef : 0xc06eacde)
                    : (dot.radius > .95f ? 0xb8b9e5ff : 0x73a8cbef));
            paint.setStrokeWidth(dot.radius * (overlay ? 1.1f : .7f));
            c.drawLine(dot.x, dot.y, dot.x - wind * .92f * 7 * dot.radius, dot.y - 7 * dot.radius, paint);
        }
        int saved = c.save();
        if (overlay) c.scale(trayScale, trayScale, x, y);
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
        if (flash > 0) {
            // A brighter crest and expanding ripple distinguish an interaction from ordinary rain.
            float rx = 44 * (1 - flash);
            float level = y - water * 9;
            paint.setColor(0xffcefaff);
            paint.setAlpha((int) (245 * flash));
            paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth(2.6f);
            c.drawOval(x - rx, level - 1 - rx * .13f, x + rx, level + 1 + rx * .13f, paint);
            paint.setStyle(Paint.Style.FILL);
            glow(c, x, level, 31 * flash, (int) (145 * flash));
        }
        for (int i = -1; i <= 1; i += 2) {
            float post = x + i * 46;
            rect(c, post - 2, y - 12, post + 2, y, 1, 0xffd89251);
            glow(c, post, y - 12, 10, 135);
            circle(c, post, y - 12, 1.8f, 0xffffe3a7);
        }
        rect(c, x - 51, y, x + 51, y + 7, 2, 0xffa25e3c);
        rect(c, x - 51, y, x + 51, y + 3, 2, 0xffffc67f);
        rect(c, x - 8, y + 3, x + 8, y + 5, 1, 0xfff1ad73);
        c.restoreToCount(saved);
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

    private float snowLimit() {
        if (overlay) return Math.min(11, h * .04f);
        return wallpaper ? .14f * h : .235f * h;
    }

    private void flakes(float dt) {
        for (int k = 0; k < weatherCount; ++k) {
            Dot dot = weather[k];
            float drift = wind * (35 + dot.vx + 5 * sin(seconds + dot.radius * 6));
            dot.x = (dot.x + drift * dt + w) % w;
            dot.y += dot.vy * dt;
            int slot = Math.min(depth.length - 1, (int) (dot.x / w * depth.length));
            if (dot.y >= h - depth[slot]) {
                depth[slot] = Math.min(snowLimit(), depth[slot] + dot.radius * 2.6f);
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
            if (overlay) circle(c, dot.x, dot.y, dot.radius + .48f, 0xb25792c8);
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
            paint.setColor(overlay ? (layer == 0 ? 0xc6d5edff : 0x9a83b4db)
                    : (layer == 0 ? 0xfff4f8ff : 0xffccdffa));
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
        if (painter != null) {
            painter.touch(px, py, tap);
            if (!wallpaper) invalidate();
            return;
        }
        quiet = 0;
        if (mode == SNOW) {
            int steps = tap ? 1 : Math.max(1, (int) (Math.hypot(aimX - px, aimY - py) / 6));
            for (int i = 1; i <= steps; i++) {
                sweep(aimX + (px - aimX) * i / steps, aimY + (py - aimY) * i / steps);
            }
        }
        aimX = mode == RAIN ? clamp(px, 52, w - 52) : px;
        aimY = mode == RAIN ? clamp(py, wallpaper ? 14 : h * .3f, h - 12) : py;
        if (mode == STARS && tap) {
            x = aimX;
            y = aimY;
            burst(x, y);
        }
        if (!wallpaper) invalidate();
    }

    /** Coordinates are local surface pixels from WallpaperService.Engine. */
    public void wallpaperTouch(int action, float px, float py) {
        if (wallpaper) surfaceTouch(action, px, py);
    }

    // Only a local layer can mirror its host's gesture. Never intercept the original event.
    void localTouch(int action, float px, float py) {
        if (local) surfaceTouch(action, px, py);
    }

    void localPoint(float px, float py, boolean down) {
        if (!local || (!down && !dragging)) return;
        surfaceTouch(!down ? MotionEvent.ACTION_CANCEL :
                dragging ? MotionEvent.ACTION_MOVE : MotionEvent.ACTION_DOWN, px, py);
    }

    private void surfaceTouch(int action, float px, float py) {
        if (paused || scale == 0) return;
        int event = action & MotionEvent.ACTION_MASK;
        if (event == MotionEvent.ACTION_CANCEL) {
            release();
            quiet = 0;
            return;
        }
        if (!Float.isFinite(px) || !Float.isFinite(py)) return;
        boolean down = event == MotionEvent.ACTION_DOWN;
        if (down) dragging = true;
        else if (!dragging || (event != MotionEvent.ACTION_MOVE && event != MotionEvent.ACTION_UP)) return;
        float sx = clamp(px / scale, 0, w);
        float sy = clamp(py / scale, 0, h);
        // A launcher may reserve the dock. A horizontal gesture higher up still sweeps the snow below.
        target(sx, mode == SNOW ? h : sy, down);
        if (down) {
            // Begin at the contact point even if the engine is drawing its first frame after idle.
            x = aimX;
            y = aimY;
            switch (mode) {
                case RAIN -> splash(x, y);
                case LIGHT -> flash = 1;
                case SNOW -> scatter(sx, sy, 0xfff1f8ff);
                // STARS already fired a burst in target().
            }
        }
        if (event == MotionEvent.ACTION_UP) release();
    }

    void waitForPulse() {
        if (painter != null) painter.waitForPulse();
    }

    /** The passive overlay gets a pulse only. It never receives another app's touch positions. */
    public void reactToTap() {
        if (!overlay || paused || scale == 0) return;
        if (painter != null) {
            painter.pulse();
            invalidate();
            return;
        }
        switch (mode) {
            case RAIN -> splash(x, y);
            case LIGHT -> flash = 1;
            case STARS -> burst(x, y);
            case SNOW -> {
                float sx = clamp(gustPosition(), w * .12f, w * .88f);
                int bin = Math.round(sx / w * (depth.length - 1));
                scatter(sx, h - depth[bin], 0xffb5dbff);
                sweep(sx, h);
            }
        }
        invalidate();
    }

    private void splash(float sx, float sy) {
        flash = 1;
        wave = 2.8f;
        water = Math.min(1, water + .28f);
        scatter(sx, sy - water * 9 * trayScale, 0xff68cef8);
    }

    private void scatter(float sx, float sy, int tint) {
        int count = (int) (25 + 14 * intensity);
        for (int i = 0; i < count; ++i) {
            float side = random.nextFloat() * 2 - 1;
            Dot droplet = spark(sx + side * 10, sy, side * 110, -74 - random.nextFloat() * 90,
                    i % 3 == 0 ? 0xfff8feff : tint);
            droplet.radius *= 1.85f;
            droplet.life *= 1.45f;
        }
    }

    private void drawFlare(Canvas c) {
        float radius = 8 + 42 * (1 - flash);
        glow(c, x, y, radius * 1.45f, (int) (200 * flash));
        paint.setColor(0xffffcc69);
        paint.setAlpha((int) (255 * flash));
        paint.setStrokeWidth(1.6f * flash + .45f);
        for (int i = 0; i < 14; ++i) {
            float angle = i * .448799f + flash * .25f;
            float dx = sin(angle);
            float dy = sin(angle + 1.5708f);
            float tip = radius + (i % 2 == 0 ? 20 : 10) * flash;
            c.drawLine(x + dx * radius, y + dy * radius, x + dx * tip, y + dy * tip, paint);
        }
    }

    @Override public boolean onTouchEvent(MotionEvent event) {
        if (overlay || wallpaper || paused || scale == 0 || !isEnabled()) return false;
        int action = event.getActionMasked();
        if (action == MotionEvent.ACTION_DOWN) {
            dragging = true;
            if (limitIdleFrames) removeCallbacks(nextFrame);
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
        if (overlay || wallpaper) return false;
        super.performClick();
        if (!dragging && !paused && scale > 0) {
            target(w * (aimX < w * .5f ? .65f : .35f), h * (mode == SNOW ? .94f : .62f), true);
        }
        return true;
    }

    private void release() {
        if (painter != null) painter.release();
        if (dragging && !local && getParent() != null) getParent().requestDisallowInterceptTouchEvent(false);
        dragging = false;
    }

    private static float clamp(float value, float min, float max) {
        return Math.max(min, Math.min(value, max));
    }

    private static float sin(float x) {
        return (float) Math.sin(x);
    }
}
