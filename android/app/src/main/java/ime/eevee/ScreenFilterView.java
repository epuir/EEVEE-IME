package ime.eevee;

import android.content.Context;
import android.graphics.Canvas;
import android.os.PowerManager;
import android.os.SystemClock;
import android.view.Display;
import android.view.View;

import java.util.Arrays;
import java.util.EnumMap;
import java.util.EnumSet;

/** Shared renderer for the in-app preview and the non-interactive overlay. */
final class ScreenFilterView extends View {
    private final SensorFeed feed = new SensorFeed(this, this::sample);
    private final EnumSet<Signal> requested = EnumSet.noneOf(Signal.class);
    private final EnumMap<Signal, float[]> readings = new EnumMap<>(Signal.class);
    private FilterPaint[] layers = new FilterPaint[0];
    private SystemTone tone;
    private final java.util.function.BiConsumer<SystemTone, float[]> onToneSample;
    private int mixAlpha = 255;
    private boolean active, visible, running, animated, released, pending;
    private long started, elapsed, lastDraw, checkPower;
    private int delay;
    private final Runnable frame = () -> {
        pending = false;
        if (running) invalidate();
    };

    ScreenFilterView(Context context) {
        this(context, null);
    }

    ScreenFilterView(Context context, java.util.function.BiConsumer<SystemTone, float[]> onToneSample) {
        super(context);
        this.onToneSample = onToneSample;
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
    }

    void setFilter(FilterDesign design) {
        if (released) return;
        requested.clear();
        tone = design == null ? null : design.tone;
        if (onToneSample != null && tone != null && tone.signal != null && tone.react != 0
                && !tone.signal.sensitive()) requested.add(tone.signal);
        animated = false;
        int count = design == null || design.strength == 0 ? 0 : design.layers.size();
        FilterPaint[] next = new FilterPaint[count];
        float total = 0;
        for (int i = 0; i < count; i++) {
            FilterDesign.Layer layer = design.layers.get(i);
            if (layer.opacity == 0) continue;
            FilterPaint previous = i < layers.length ? layers[i] : null;
            next[i] = new FilterPaint(layer, i, previous);
            total += next[i].density;
        }
        // Cap the combined opacity, not each texture independently. Sparse highlights
        // (rain, glints and scratches) shouldn't disappear when more layers are added.
        float strength = count == 0 ? 0f : design.strength * .01f;
        mixAlpha = total <= 1 ? 255 : (int) (255 * Math.expm1(-strength) / Math.expm1(-strength * total));
        for (FilterPaint layer : next) {
            if (layer == null || !layer.setStrength(strength)) continue;
            FilterDesign.Layer spec = layer.spec;
            animated |= spec.speed > 0;
            if (spec.signal != null && !spec.signal.sensitive() && spec.react != 0) {
                requested.add(spec.signal);
            }
        }
        layers = next;
        readings.keySet().retainAll(requested);
        update();
    }

    void setActive(boolean enabled) {
        if (released || active == enabled) return;
        active = enabled;
        update();
    }

    void release() {
        if (released) return;
        setFilter(null);
        active = false;
        released = true;
    }

    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        visible = isShown() && getWindowVisibility() == VISIBLE;
        update();
    }

    @Override public void onVisibilityAggregated(boolean isVisible) {
        super.onVisibilityAggregated(isVisible);
        visible = isVisible;
        update();
    }

    @Override protected void onDetachedFromWindow() {
        visible = false;
        update();
        super.onDetachedFromWindow();
    }

    private void update() {
        if (pending) removeCallbacks(frame);
        pending = false;
        boolean shouldRun = active && visible && isAttachedToWindow() && (animated || !requested.isEmpty());
        if (shouldRun != running) {
            if (shouldRun) {
                started = SystemClock.uptimeMillis();
                checkPower = 0;
            } else elapsed += SystemClock.uptimeMillis() - started;
            running = shouldRun;
        }
        if (running) feed.start(requested);
        else {
            feed.stop();
            readings.clear();
        }
        invalidate();
    }

    private void sample(Signal signal, float... values) {
        if (!running || !requested.contains(signal)) return;
        if (onToneSample != null && tone != null && signal == tone.signal) onToneSample.accept(tone, values);
        float[] next = signal.valid(values) ? values : null;
        if (Arrays.equals(readings.get(signal), next)) return;
        if (next == null) readings.remove(signal);
        else readings.put(signal, next);
        // A signal used only for system tint does not require redrawing static filter layers.
        for (FilterPaint layer : layers) {
            if (layer != null && layer.spec.signal == signal && layer.spec.react != 0) {
                schedule();
                return;
            }
        }
    }

    // GPU rendering follows vsync. On the software path or in battery saver, target
    // approximately 30 Hz by scheduling halfway before the desired display frame.
    static int frameDelay(float hz, boolean hardware, boolean saving) {
        if (hardware && !saving) return 0;
        if (!Float.isFinite(hz) || hz <= 0) hz = 60;
        int frames = Math.round(hz / 30f);
        return frames <= 1 ? 0 : Math.round((frames - .5f) * 1000 / hz);
    }

    private void schedule() {
        if (!running || pending) return;
        pending = true;
        long now = SystemClock.uptimeMillis();
        if (now >= checkPower) {
            Display display = getDisplay();
            PowerManager power = getContext().getSystemService(PowerManager.class);
            delay = frameDelay(display == null ? 60 : display.getRefreshRate(), isHardwareAccelerated(),
                    power != null && power.isPowerSaveMode());
            checkPower = now + 2000;
        }
        postOnAnimationDelayed(frame, Math.max(0, lastDraw + delay - now));
    }

    @Override protected void onDraw(Canvas canvas) {
        if (!active || layers.length == 0 || getWidth() == 0 || getHeight() == 0) return;
        lastDraw = SystemClock.uptimeMillis();
        float seconds = (elapsed + (running ? lastDraw - started : 0)) * .001f;
        int saved = mixAlpha < 255 ? canvas.saveLayerAlpha(0, 0, getWidth(), getHeight(), mixAlpha) : -1;
        for (FilterPaint layer : layers) {
            if (layer == null) continue;
            Signal signal = layer.spec.signal;
            layer.draw(canvas, getWidth(), getHeight(), seconds, signal == null ? null : readings.get(signal));
        }
        if (saved != -1) canvas.restoreToCount(saved);
        if (animated) schedule();
    }
}
