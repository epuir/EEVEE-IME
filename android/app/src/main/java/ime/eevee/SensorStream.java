package ime.eevee;

import android.Manifest;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.hardware.Sensor;
import android.hardware.SensorEvent;
import android.hardware.SensorEventListener;
import android.hardware.SensorManager;
import android.hardware.display.DisplayManager;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.view.Display;
import android.view.Surface;
import android.view.View;

import java.util.Collections;
import java.util.EnumMap;
import java.util.HashMap;
import java.util.Map;
import java.util.Set;

/** A main-thread subscription per visible owner. Shared hardware has one listener per sensor type. */
final class SensorStream {
    interface Sink { void sample(Signal signal, float... values); }

    private final View view;
    private final Context app;
    private final SensorManager manager;
    private final Sink sink;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Map<Signal, int[]> inputs = new EnumMap<>(Signal.class);
    private final Map<Integer, Channel> channels = new HashMap<>();
    private BroadcastReceiver battery;
    private SensorMic microphone;

    private final float[] rotation = new float[9];
    private float[] gravity, field;
    private float right, down, pressure;
    private boolean tilted;
    private final Motion motion = new Motion();
    private int firstStep, steps;

    SensorStream(View view, Sink sink) {
        this(view.getContext(), view, sink);
    }

    // System color changes may follow a sensor without creating a window.
    SensorStream(Context context, View view, Sink sink) {
        this.view = view;
        this.sink = sink;
        app = context.getApplicationContext();
        manager = app.getSystemService(SensorManager.class);
    }

    private static int gravitySensor(SensorManager manager) {
        return manager.getDefaultSensor(Sensor.TYPE_GRAVITY) == null
                ? Sensor.TYPE_ACCELEROMETER : Sensor.TYPE_GRAVITY;
    }

    private static int[] types(SensorManager manager, Signal signal) {
        return switch (signal) {
            case TILT -> new int[]{gravitySensor(manager)};
            case ACCEL -> new int[]{Sensor.TYPE_ACCELEROMETER};
            case GYRO -> new int[]{Sensor.TYPE_GYROSCOPE};
            case MAGNET -> new int[]{Sensor.TYPE_MAGNETIC_FIELD};
            case COMPASS -> {
                for (int type : new int[]{Sensor.TYPE_ROTATION_VECTOR, Sensor.TYPE_GEOMAGNETIC_ROTATION_VECTOR}) {
                    if (manager.getDefaultSensor(type) != null) yield new int[]{type};
                }
                yield new int[]{gravitySensor(manager), Sensor.TYPE_MAGNETIC_FIELD};
            }
            case LIGHT -> new int[]{Sensor.TYPE_LIGHT};
            case NEAR -> new int[]{Sensor.TYPE_PROXIMITY};
            case PRESSURE -> new int[]{Sensor.TYPE_PRESSURE};
            case STEPS -> new int[]{manager.getDefaultSensor(Sensor.TYPE_STEP_COUNTER) != null
                    ? Sensor.TYPE_STEP_COUNTER : Sensor.TYPE_STEP_DETECTOR};
            default -> new int[0];
        };
    }

    static boolean supported(Context app, Signal signal) {
        try {
            if (signal == Signal.BATTERY) return app.getSystemService(BatteryManager.class) != null;
            if (signal == Signal.MIC) return app.getPackageManager().hasSystemFeature(PackageManager.FEATURE_MICROPHONE);
            // Some systems hide the step sensors from SensorManager until permission is granted.
            if (signal == Signal.STEPS && (app.getPackageManager().hasSystemFeature(PackageManager.FEATURE_SENSOR_STEP_COUNTER)
                    || app.getPackageManager().hasSystemFeature(PackageManager.FEATURE_SENSOR_STEP_DETECTOR))) return true;
            SensorManager manager = app.getSystemService(SensorManager.class);
            if (manager == null) return false;
            int[] requested = types(manager, signal);
            for (int type : requested) if (manager.getDefaultSensor(type) == null) return false;
            return requested.length > 0;
        } catch (RuntimeException missing) { return false; }
    }

    // Diff subscriptions. Toggling another input must not interrupt recording or reset baselines.
    void start(Set<Signal> signals) {
        inputs.keySet().retainAll(signals);
        if (!signals.contains(Signal.BATTERY) && battery != null) {
            try { app.unregisterReceiver(battery); } catch (RuntimeException ignored) {}
            battery = null;
        }
        if (!signals.contains(Signal.MIC) && microphone != null) {
            microphone.stop();
            microphone = null;
        }
        for (Signal signal : signals) {
            if (inputs.containsKey(signal) || signal == Signal.CAMERA || signal == Signal.SPEED) continue;
            boolean ok;
            try {
                ok = switch (signal) {
                    case BATTERY -> watchBattery();
                    case MIC -> watchSound();
                    default -> watchSensor(signal);
                };
            } catch (RuntimeException unavailable) { ok = false; }
            if (!ok) sink.sample(signal);
            else if (signal == Signal.STEPS) sink.sample(signal, 0);
        }
        channels.entrySet().removeIf(entry -> {
            for (int[] list : inputs.values()) for (int type : list) if (type == entry.getKey()) return false;
            try { manager.unregisterListener(entry.getValue()); } catch (RuntimeException ignored) {}
            return true;
        });
        if (!inputs.containsKey(Signal.COMPASS)) gravity = field = null;
    }

    void stop() { start(Collections.emptySet()); }

    // Wallpaper views render directly into a Surface and may have no attached display.
    private Display screen() {
        Display attached = view == null ? null : view.getDisplay();
        if (attached != null) return attached;
        DisplayManager displays = app.getSystemService(DisplayManager.class);
        return displays == null ? null : displays.getDisplay(Display.DEFAULT_DISPLAY);
    }

    private boolean watchSensor(Signal signal) {
        if (manager == null || (signal == Signal.STEPS && Build.VERSION.SDK_INT >= 29
                && app.checkSelfPermission(Manifest.permission.ACTIVITY_RECOGNITION) != PackageManager.PERMISSION_GRANTED)) {
            return false;
        }
        int[] requested = types(manager, signal);
        if (requested.length == 0) return false;
        for (int type : requested) {
            if (channels.containsKey(type)) continue;
            Sensor sensor = manager.getDefaultSensor(type);
            if (sensor == null) return false;
            Display display = screen();
            int period = periodUs(type, view != null, display == null ? 60f : display.getRefreshRate(),
                    sensor.getMinDelay());
            Channel channel = new Channel(type, period);
            if (!manager.registerListener(channel, sensor, period, main)) return false;
            channels.put(type, channel);
        }
        switch (signal) {
            case TILT -> tilted = false;
            case ACCEL -> motion.reset();
            case PRESSURE -> pressure = 0;
            case STEPS -> { firstStep = -1; steps = 0; }
            default -> {}
        }
        inputs.put(signal, requested);
        return true;
    }

    private boolean watchSound() {
        if (app.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) return false;
        microphone = new SensorMic(app, main, values -> {
            if (values.length == 0) {
                inputs.remove(Signal.MIC);
                microphone = null;
            }
            sink.sample(Signal.MIC, values);
        });
        inputs.put(Signal.MIC, new int[0]);
        microphone.start();
        return true;
    }

    private boolean watchBattery() {
        BroadcastReceiver listener = new BroadcastReceiver() {
            @Override public void onReceive(Context context, Intent data) {
                if (battery != this || !Intent.ACTION_BATTERY_CHANGED.equals(data.getAction())) return;
                sink.sample(Signal.BATTERY, batteryValues(data));
            }
        };
        IntentFilter filter = new IntentFilter(Intent.ACTION_BATTERY_CHANGED);
        if (Build.VERSION.SDK_INT >= 33) app.registerReceiver(listener, filter, Context.RECEIVER_NOT_EXPORTED);
        else app.registerReceiver(listener, filter);
        battery = listener;
        inputs.put(Signal.BATTERY, new int[0]);
        return true;
    }

    static float[] batteryValues(Intent data) {
        int level = data.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
        int scale = data.getIntExtra(BatteryManager.EXTRA_SCALE, 0);
        int temperature = data.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, Integer.MIN_VALUE);
        int status = data.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);
        if (level < 0 || scale <= 0 || level > scale || temperature < -1000 || temperature > 1500
                || !data.getBooleanExtra(BatteryManager.EXTRA_PRESENT, true)) return new float[0];
        boolean charging = status == BatteryManager.BATTERY_STATUS_CHARGING
                || (status == BatteryManager.BATTERY_STATUS_FULL && data.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0);
        return new float[]{level / (float) scale, charging ? 1 : 0, temperature * .1f};
    }

    // Match visual motion to the display without requesting Android's high sampling rate permission.
    // A background trigger or slow scalar measurement does not benefit from display-rate sampling.
    static int periodUs(int type, boolean visual, float hz, int minDelay) {
        boolean motion = switch (type) {
            case Sensor.TYPE_GRAVITY, Sensor.TYPE_ACCELEROMETER, Sensor.TYPE_GYROSCOPE,
                    Sensor.TYPE_MAGNETIC_FIELD, Sensor.TYPE_ROTATION_VECTOR,
                    Sensor.TYPE_GEOMAGNETIC_ROTATION_VECTOR -> true;
            default -> false;
        };
        if (!visual || !motion) return 50_000;
        if (!Float.isFinite(hz) || hz < 20) hz = 60;
        return Math.max(minDelay, Math.max(5_000, Math.round(1_000_000f / hz)));
    }

    private final class Channel implements SensorEventListener {
        final int type;
        final long interval;
        long last, due;
        Channel(int type, int periodUs) {
            this.type = type;
            interval = periodUs * 1000L;
        }

        @Override public void onSensorChanged(SensorEvent event) {
            if (channels.get(type) != this) return;
            float[] v = event.values;
            if (v.length == 0) return;
            for (float value : v) if (!Float.isFinite(value)) return;
            // Preserve steps and discrete changes. Advance a rolling deadline so minor clock
            // jitter or a HAL running slightly fast cannot halve the effective update rate.
            long t = event.timestamp;
            if (event.sensor.getReportingMode() == Sensor.REPORTING_MODE_CONTINUOUS) {
                if (t > last && t + interval / 8 < due) return;
                due = (t <= last || t - due > interval ? t : due) + interval;
            }
            float elapsed = last > 0 && t > last ? Math.min(5f, (t - last) / 50_000_000f) : 1f;
            last = t;
            switch (type) {
                case Sensor.TYPE_LIGHT -> sink.sample(Signal.LIGHT, Math.max(0, v[0]));
                case Sensor.TYPE_PROXIMITY -> sink.sample(Signal.NEAR,
                        v[0] < Math.min(5, event.sensor.getMaximumRange()) ? 1 : 0);
                case Sensor.TYPE_PRESSURE -> {
                    if (v[0] < 100 || v[0] > 1200) return;
                    if (pressure == 0) pressure = v[0];
                    sink.sample(Signal.PRESSURE, v[0], SensorManager.getAltitude(pressure, v[0]));
                }
                case Sensor.TYPE_STEP_COUNTER -> {
                    if (v[0] < 0) return;
                    int total = (int) v[0];
                    if (firstStep < 0 || total < firstStep) firstStep = total;
                    sink.sample(Signal.STEPS, Math.max(0, total - firstStep));
                }
                case Sensor.TYPE_STEP_DETECTOR -> { if (v[0] > 0) sink.sample(Signal.STEPS, ++steps); }
                default -> { if (v.length >= 3) vector(type, v, elapsed); }
            }
        }

        @Override public void onAccuracyChanged(Sensor sensor, int accuracy) {}
    }

    private void vector(int type, float[] values, float elapsed) {
        float x = values[0], y = values[1], z = values[2];
        if (type == Sensor.TYPE_ACCELEROMETER && inputs.containsKey(Signal.ACCEL)) {
            sink.sample(Signal.ACCEL, x, y, z, motion.shake(x, y, z, elapsed));
        } else if (type == Sensor.TYPE_GYROSCOPE) {
            sink.sample(Signal.GYRO, x, y, z);
            return;
        } else if (type == Sensor.TYPE_MAGNETIC_FIELD && inputs.containsKey(Signal.MAGNET)) {
            sink.sample(Signal.MAGNET, x, y, z);
        }
        int[] tilt = inputs.get(Signal.TILT);
        int[] compass = inputs.get(Signal.COMPASS);
        boolean applyTilt = tilt != null && tilt[0] == type;
        if (!applyTilt && compass == null) return;
        Display display = screen();
        int angle = display == null ? Surface.ROTATION_0 : display.getRotation();
        if (applyTilt) {
            float mix = !tilted ? 1f : 1f - (float)Math.pow(type == Sensor.TYPE_ACCELEROMETER ? .76 : .5, elapsed);
            right += (unit(TiltInput.horizontal(angle, x, y)) - right) * mix;
            down += (unit(TiltInput.horizontal(angle, -y, x)) - down) * mix;
            tilted = true;
            sink.sample(Signal.TILT, right, down);
        }
        if (compass == null) return;
        if (compass.length == 1) {
            if (type != compass[0]) return;
            SensorManager.getRotationMatrixFromVector(rotation, values);
        } else {
            if (type == compass[0]) gravity = values.clone();
            else if (type == compass[1]) field = values.clone();
            else return;
            if (gravity == null || field == null || !SensorManager.getRotationMatrix(rotation, null, gravity, field)) return;
        }
        float heading = heading(rotation, angle);
        if (Float.isFinite(heading)) sink.sample(Signal.COMPASS, heading);
        else sink.sample(Signal.COMPASS);
    }

    private static float unit(float value) {
        return Math.max(-1, Math.min(1, value / SensorManager.GRAVITY_EARTH));
    }

    // Horizontal projection of the current screen's top edge in the east/north reference frame.
    static float heading(float[] matrix, int angle) {
        float east = TiltInput.horizontal(angle, -matrix[1], matrix[0]);
        float north = TiltInput.horizontal(angle, -matrix[4], matrix[3]);
        if (east * east + north * north < .0001f) return Float.NaN;
        return (float) ((Math.toDegrees(Math.atan2(east, north)) + 360) % 360);
    }

    /** Low-pass gravity estimate and a short peak hold so a shake survives frame decimation. */
    static final class Motion {
        private float gx, gy, gz, peak;
        private boolean ready;

        void reset() { ready = false; }

        float shake(float x, float y, float z) {
            return shake(x, y, z, 1f);
        }

        // Keep the same physical decay time as the original 50 ms sampling interval.
        float shake(float x, float y, float z, float elapsed) {
            if (!ready) {
                gx = x; gy = y; gz = z;
                ready = true;
                return peak = 0;
            }
            float dx = x - gx, dy = y - gy, dz = z - gz;
            float mix = 1f - (float)Math.pow(.84, elapsed);
            gx += mix * dx; gy += mix * dy; gz += mix * dz;
            float force = (float) Math.sqrt(dx * dx + dy * dy + dz * dz);
            return peak = Math.max(peak * (float)Math.pow(.74, elapsed), Math.min(1, Math.max(0, (force - .35f) / 12f)));
        }
    }
}
