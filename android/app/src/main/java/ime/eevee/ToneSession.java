package ime.eevee;

import android.content.Context;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/** The overlay owns a confirmed plan. Sensor callbacks only replace a pending numeric target. */
final class ToneSession {
    private static final Handler MAIN = new Handler(Looper.getMainLooper());
    private static final ExecutorService IO = Executors.newSingleThreadExecutor();
    private static final Set<Runnable> listeners = new LinkedHashSet<>();
    private static final long INTERVAL_MS = 8000;
    private static final Runnable flush = ToneSession::send;
    private static android.app.Application app;
    private static int channels;
    // Only an explicit, recent, read-only test can advertise ADB features to a model.
    private static int probed, probeGeneration;
    private static long probedAt;
    private static FilterPlan owner;
    private static SystemTone base, latest, sent;
    private static long next;
    private static volatile int epoch;
    private static boolean failed, writing, queued, restoring, checking;
    private static String status = "", capabilities = "";

    private ToneSession() {}

    static void watch(Runnable changed) { listeners.add(changed); }
    static void unwatch(Runnable changed) { listeners.remove(changed); }
    private static void changed() {
        for (Runnable listener : new ArrayList<>(listeners)) listener.run();
    }

    static String status() { return status; }
    static boolean fresh() {
        return probedAt > 0 && SystemClock.elapsedRealtime() - probedAt < 300_000L;
    }
    static int supportedChannels() { return fresh() ? probed : 0; }
    static String capabilities() {
        return probedAt > 0 && !fresh() ? "检测结果已过期，请重新检测" : capabilities;
    }
    static void forgetProbe() {
        probeGeneration++;
        probed = 0;
        probedAt = 0;
        capabilities = "";
    }
    static boolean checking() { return checking; }
    static boolean restoring() { return restoring; }

    // Recheck in the bridge process, which owns both the saved port and the live connection.
    static void preflight(Context context, java.util.function.Consumer<Bundle> ready) {
        Context local = context.getApplicationContext();
        IO.execute(() -> {
            Bundle result = call(local, ToneProvider.CHECK, null, null);
            MAIN.post(() -> ready.accept(result));
        });
    }

    static void probe(Context context) {
        if (checking || !EffectPrefs.enhanced(context)) return;
        Context local = context.getApplicationContext();
        forgetProbe();
        int generation = probeGeneration;
        checking = true;
        capabilities = "正在检测本机调色能力…";
        changed();
        IO.execute(() -> {
            Bundle answer = call(local, ToneProvider.PROBE, null, null);
            MAIN.post(() -> {
                checking = false;
                if (generation == probeGeneration && EffectPrefs.enhanced(local)) {
                    capabilities = answer.getString("text", "");
                    if (answer.getBoolean("ok")) {
                        probed = answer.getInt("channels");
                        probedAt = SystemClock.elapsedRealtime();
                    }
                }
                changed();
            });
        });
    }

    // Called from OverlayService on confirmed plan changes, schedule ticks, pause and screen state.
    static void sync(Context context, FilterPlan plan, FilterDesign visible) {
        FilterPlan active = plan != null && plan.hasTone() && EffectPrefs.enhanced(context) ? plan : null;
        SystemTone tone = active == null || visible == null ? null : visible.tone;
        if (active == owner && (base == tone || failed && tone != null)) return;
        app = (android.app.Application) context.getApplicationContext();
        boolean wasRunning = base != null;
        if (active != owner) failed = false;
        owner = active;
        if (!wasRunning && tone == null) return;
        base = tone;
        epoch++;
        MAIN.removeCallbacks(flush);
        latest = sent = null;
        queued = writing = false;
        next = 0;
        if (base == null) {
            if (wasRunning) restore();
            return;
        }
        restoring = false;
        status = "正在应用系统调色…";
        latest = base.resolved(null);
        queued = true;
        MAIN.postDelayed(flush, base.signal == null ? 0 : 650);
        changed();
    }

    static void sample(SystemTone source, float[] values) {
        if (base == null || base != source || failed || base.signal == null || !base.signal.valid(values)) return;
        SystemTone target = base.resolved(values);
        if (target.equals(latest)) return;
        latest = target;
        schedule();
    }

    private static void schedule() {
        if (!writing && !queued && !failed && latest != null && ToneSettings.needsUpdate(channels, sent, latest)) {
            queued = true;
            MAIN.postAtTime(flush, Math.max(next, SystemClock.uptimeMillis() + 250));
        }
    }

    private static void send() {
        queued = false;
        if (base == null || writing || failed || latest == null || !ToneSettings.needsUpdate(channels, sent, latest)) return;
        int version = epoch;
        SystemTone goal = latest;
        boolean first = sent == null;
        SystemTone source = base;
        writing = true;
        sent = goal;
        IO.execute(() -> {
            if (version != epoch) return;
            Bundle answer = call(app, ToneProvider.APPLY, goal, source);
            MAIN.post(() -> {
                if (version != epoch) return;
                writing = false;
                channels = answer.getInt("channels");
                failed = !answer.getBoolean("ok");
                if (failed) forgetProbe();
                next = SystemClock.uptimeMillis() + INTERVAL_MS;
                status = answer.getString("text", "");
                if (first || failed) tell();
                changed();
                schedule();
            });
        });
    }

    // A manual restore also disarms scheduled changes. The editable recipe remains intact.
    static void restoreNow(Context context) {
        if (restoring) return;
        app = (android.app.Application) context.getApplicationContext();
        FilterPlan current = TaskSession.filters;
        if (current != null && current.hasTone())
            TaskSession.filters(current.withoutTone(), TaskSession.filtersPaused);
        if (restoring) return; // Service already requested restoration during the transition.
        sync(context, null, null);
        if (!restoring) restore();
    }

    private static void restore() {
        int version = ++epoch;
        restoring = true;
        status = "正在恢复系统原色…";
        changed();
        IO.execute(() -> {
            // Always drain a restore after any in-flight write, even if a new plan is queued.
            Bundle result = call(app, ToneProvider.RESTORE, null, null);
            MAIN.post(() -> {
                if (version != epoch) return;
                restoring = false;
                status = result.getString("text", "");
                if (!result.getBoolean("ok") || TaskSession.inApp()) tell();
                changed();
            });
        });
    }

    private static void tell() {
        if (!status.isEmpty()) Toast.makeText(app, status, Toast.LENGTH_LONG).show();
    }

    static Bundle call(Context context, String method, SystemTone goal, SystemTone source) {
        Bundle failure = new Bundle();
        if (!ToneProvider.RESTORE.equals(method) && !EffectPrefs.enhanced(context)) {
            failure.putString("text", "通用模式不会连接本机 ADB。");
            return failure;
        }
        if (Build.VERSION.SDK_INT < 30) {
            failure.putString("text", "本机 ADB 需要 Android 11 或更高版本。");
            return failure;
        }
        Bundle params = new Bundle();
        if (goal != null) {
            params.putInt("saturation", goal.saturation);
            params.putInt("warmth", goal.warmth);
            boolean linked = source != null && source.signal != null && source.react != 0;
            params.putBoolean("grayLink", linked && source.saturation == 0);
            params.putBoolean("warmthLink", linked && source.warmth > 0);
        }
        try {
            Uri uri = Uri.parse("content://" + context.getPackageName() + ".tone");
            Bundle response = context.getContentResolver().call(uri, method, null, params);
            if (response != null) return response;
        } catch (RuntimeException unavailable) { /* The isolated bridge can retire after a timeout. */ }
        failure.putString("text", "本机 ADB 未响应，请重新连接后重试。");
        return failure;
    }
}
