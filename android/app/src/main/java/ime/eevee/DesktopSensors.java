package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.view.View;

import java.util.EnumSet;
import java.util.HashSet;
import java.util.Set;
import java.util.function.Consumer;

/** One visible launcher session. Only native controls select inputs, never the desktop script. */
final class DesktopSensors implements AutoCloseable {
    private static final EnumSet<Signal> INPUTS = EnumSet.of(Signal.TILT, Signal.ACCEL, Signal.GYRO,
            Signal.MAGNET, Signal.COMPASS, Signal.LIGHT, Signal.NEAR, Signal.PRESSURE, Signal.BATTERY);
    private final SensorFeed feed;
    private final SensorFrame frame = new SensorFrame();
    private final View host;
    private final Consumer<String> sink;
    private boolean pending, closed;

    DesktopSensors(View host, String source, int mask, Consumer<String> sink) {
        this.host = host;
        this.sink = sink;
        feed = new SensorFeed(host, this::sample);
        sink.accept(frame.json());
        if (source != null && !source.isEmpty()) feed.start(inputs(host.getContext(), mask));
    }

    private void sample(Signal signal, float... values) {
        if (closed || !INPUTS.contains(signal)) return;
        frame.sample(signal, values);
        // Coalesce fast, simultaneous readings without dropping a slower sensor's last value.
        if (pending) return;
        pending = true;
        host.postOnAnimation(publish);
    }

    private final Runnable publish = this::publishSensors;

    private void publishSensors() {
        pending = false;
        if (!closed) sink.accept(frame.json());
    }

    @Override public void close() {
        if (closed) return;
        closed = true;
        host.removeCallbacks(publish);
        feed.stop();
        frame.clear();
    }

    static EnumSet<Signal> inputs(Context c, int mask) {
        EnumSet<Signal> result = INPUTS.clone();
        result.removeIf(s -> (mask & (1 << s.ordinal())) == 0 || (c != null && !s.supported(c)));
        return result;
    }

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("desktop_sensors", Context.MODE_PRIVATE);
    }

    // Use the same full-source fingerprint as sound, in a separate preferences file.
    // Persist names instead of ordinal bits so enum changes cannot enable new inputs.
    static int selected(Context c, String source, boolean legacyTilt) {
        if (source == null || source.isEmpty()) return 0;
        Set<String> saved = prefs(c).getStringSet(SynthBus.key(source), null);
        EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
        for (Signal s : INPUTS) {
            boolean selected = saved == null ? legacyTilt && s == Signal.TILT : saved.contains(s.name());
            if (selected && s.supported(c)) enabled.add(s);
        }
        return Signal.overlayMask(enabled);
    }

    static void save(Context c, String key, EnumSet<Signal> enabled) {
        Set<String> names = new HashSet<>();
        for (Signal s : INPUTS) if (enabled.contains(s) && s.supported(c)) names.add(s.name());
        prefs(c).edit().putStringSet(key, names).apply();
    }

    static String summary(int mask) {
        EnumSet<Signal> enabled = inputs(null, mask);
        if (enabled.isEmpty()) return "关闭";
        return enabled.size() > 2 ? enabled.size() + " 项已开启" : Signal.names(enabled);
    }

    static String api(Context c) {
        StringBuilder out = new StringBuilder("\nf.sensors 是用户主动开启的传感器快照。仅当对应 Available 为 true 时才读取同级字段，"
                + "否则保留触摸交互，不伪造数据。");
        out.append(c == null ? "可选字段" : "本机支持的字段");
        for (Signal s : inputs(c, -1)) {
            out.append("\n").append(s.title).append(" ").append(s.available).append(" → ")
                    .append(String.join(",", s.fields));
        }
        return out.append("\ntiltX/Y 向右、向下为正，范围 -1..1。shake 和 battery 为 0..1，gyro 为 rad/s，"
                + "heading 为度，pressure 为 hPa，relativeHeight 为米，near 和 charging 为布尔值。\n").toString();
    }
}
