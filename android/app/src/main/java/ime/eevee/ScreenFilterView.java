package ime.eevee;

import android.content.Context;
import android.graphics.Canvas;
import android.os.SystemClock;
import android.view.View;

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
    private long started, elapsed, lastDraw;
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
            if (shouldRun) started = SystemClock.uptimeMillis();
            else elapsed += SystemClock.uptimeMillis() - started;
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
        if (signal.valid(values)) readings.put(signal, values);
        else readings.remove(signal);
        if (onToneSample != null && tone != null && signal == tone.signal) onToneSample.accept(tone, values);
        schedule();
    }

    private void schedule() {
        if (!running || pending) return;
        pending = true;
        postOnAnimationDelayed(frame, Math.max(0, lastDraw + 32 - SystemClock.uptimeMillis()));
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
