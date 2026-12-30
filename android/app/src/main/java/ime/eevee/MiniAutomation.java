package ime.eevee;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;

import java.time.LocalDate;
import java.time.Instant;
import java.time.ZonedDateTime;
import java.util.Collections;

/** One user-started local rule. No boot receiver, wake lock, exact alarm, or background launches. */
final class MiniAutomation {
    private final Context app;
    private final MiniSpec.Rule rule;
    private final Runnable fire;
    private final Handler timer = new Handler(Looper.getMainLooper());
    private final Runnable check = this::checkClock;
    private final Edges edges = new Edges();
    private long due;
    private LocalDate lastDay;
    private boolean active, listening, sensorMissing;
    private SensorStream shake;

    MiniAutomation(Context context, MiniSpec.Rule rule, Runnable fire) {
        this.app = context.getApplicationContext();
        this.rule = rule;
        this.fire = fire;
    }

    void start(boolean unlocked) {
        active = true;
        switch (rule.trigger) {
            case "interval", "daily" -> resetClock();
            case "charging", "unplugged", "batteryLow" -> {
                IntentFilter battery = new IntentFilter(Intent.ACTION_BATTERY_CHANGED);
                if (Build.VERSION.SDK_INT >= 33) app.registerReceiver(power, battery, Context.RECEIVER_NOT_EXPORTED);
                else app.registerReceiver(power, battery);
                listening = true;
            }
            case "shake" -> {
                if (!Signal.ACCEL.supported(app)) throw new IllegalStateException("No accelerometer");
                screen(unlocked);
            }
            default -> throw new IllegalArgumentException("Unknown trigger");
        }
    }

    void stop() {
        active = false;
        timer.removeCallbacks(check);
        if (listening) app.unregisterReceiver(power);
        listening = false;
        stopMotion();
    }

    void resetClock() {
        if (!active) return;
        if ("interval".equals(rule.trigger)) {
            if (due == 0L) due = SystemClock.elapsedRealtime() + rule.value * 1000L;
        } else if ("daily".equals(rule.trigger)) {
            due = nextDay(ZonedDateTime.now(), rule.value, lastDay);
        } else return;
        checkClock();
    }

    static long nextDay(ZonedDateTime now, int minute, LocalDate lastDay) {
        LocalDate date = now.toLocalDate();
        ZonedDateTime target = date.atTime(minute / 60, minute % 60).atZone(now.getZone());
        if (!target.isAfter(now) || date.equals(lastDay))
            target = date.plusDays(1).atTime(minute / 60, minute % 60).atZone(now.getZone());
        return target.toInstant().toEpochMilli();
    }

    // Use local wall time for daily rules, monotonic time for intervals. Coalesce missed ticks after sleep.
    private void checkClock() {
        timer.removeCallbacks(check);
        boolean daily = "daily".equals(rule.trigger);
        if (!active || (!daily && !"interval".equals(rule.trigger))) return;
        long now = daily ? System.currentTimeMillis() : SystemClock.elapsedRealtime();
        if (now >= due) {
            if (daily) {
                ZonedDateTime local = ZonedDateTime.now();
                lastDay = Instant.ofEpochMilli(due).atZone(local.getZone()).toLocalDate();
                due = nextDay(local, rule.value, lastDay);
            } else due = now + rule.value * 1000L;
            fire.run();
        }
        if (active) timer.postDelayed(check, Math.max(1L, due - now));
    }

    void screen(boolean unlocked) {
        if (!active) return;
        if (!"shake".equals(rule.trigger)) {
            if (unlocked) checkClock();
            return;
        }
        if (!unlocked) { stopMotion(); return; }
        if (shake != null) return;
        shake = new SensorStream(app, null, (signal, values) -> {
            if (!active || shake == null) return;
            if (values.length < 4) { sensorMissing = true; return; }
            if (edges.shaken(values[3], SystemClock.elapsedRealtime())) fire.run();
        });
        shake.start(Collections.singleton(Signal.ACCEL));
        if (sensorMissing) throw new IllegalStateException("Cannot start accelerometer");
    }

    private void stopMotion() {
        if (shake != null) shake.stop();
        shake = null;
    }

    private final BroadcastReceiver power = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (!active || !Intent.ACTION_BATTERY_CHANGED.equals(intent.getAction())
                    || !intent.getBooleanExtra(BatteryManager.EXTRA_PRESENT, true)) return;
            boolean match;
            if ("batteryLow".equals(rule.trigger)) {
                int level = intent.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
                int scale = intent.getIntExtra(BatteryManager.EXTRA_SCALE, -1);
                if (level < 0 || scale <= 0 || level > scale) return;
                match = level * 100L <= rule.value * (long) scale;
            } else {
                int plugged = intent.getIntExtra(BatteryManager.EXTRA_PLUGGED, -1);
                if (plugged < 0) return;
                match = "charging".equals(rule.trigger) ? plugged > 0 : plugged == 0;
            }
            if (edges.entered(match)) fire.run();
        }
    };

    static final class Edges {
        private boolean initialized, wasTrue, moving;
        private long nextShake;

        // ACTION_BATTERY_CHANGED sends an initial sticky value, not a new transition.
        boolean entered(boolean value) {
            boolean hit = initialized && !wasTrue && value;
            initialized = true;
            wasTrue = value;
            return hit;
        }

        boolean shaken(float strength, long now) {
            if (strength < .25f) moving = false;
            if (moving || strength < .7f) return false;
            moving = true;
            if (now < nextShake) return false;
            nextShake = now + 3000L;
            return true;
        }
    }
}
