package ime.eevee;

import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.net.Uri;
import android.os.Bundle;
import android.provider.Settings;
import android.util.Base64;
import android.widget.Switch;
import android.widget.Toast;

import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.Set;

import ime.eevee.TaskBook.Entry;

/** Local switch settings, never a permission grant. Only an explicit choice writes a sensitive switch. */
final class SignalChoices {
    static final int PERMISSION = 81;
    private static final String PENDING = "requestedSignal", REMEMBER = "rememberSignal";
    private final Page page;
    private final SharedPreferences prefs;
    private final Entry task;
    private final String key;
    private final Runnable changed;
    private final EnumSet<Signal> once = EnumSet.noneOf(Signal.class);
    final EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
    private Signal pending;
    private boolean remember;

    SignalChoices(Page page, Entry task, Bundle state, Runnable changed) {
        this.page = page;
        this.task = task;
        this.changed = changed;
        prefs = page.getSharedPreferences("sensor_choices", Context.MODE_PRIVATE);
        key = key(task);
        if (state != null && state.containsKey(PENDING)) {
            for (Signal s : signals()) {
                if (s.sensitive() && s.name().equals(state.getString(PENDING))) pending = s;
            }
            remember = state.getBoolean(REMEMBER);
        }
        refresh();
    }

    // Renaming or changing speed is harmless. A different drawing must ask again.
    static String key(Entry task) {
        if (task == null) return "center";
        String identity = task.id + "\0" + task.creative.engine + "\0" + task.creative.source;
        try {
            byte[] id = MessageDigest.getInstance("SHA-256").digest(identity.getBytes(StandardCharsets.UTF_8));
            return "task." + Base64.encodeToString(id, Base64.NO_WRAP | Base64.URL_SAFE);
        } catch (NoSuchAlgorithmException impossible) { throw new AssertionError(impossible); }
    }

    static int recoverMask(Context context, Entry task, int mask) {
        if (task.creative == null) return 0;
        EnumSet<Signal> allowed = Signal.overlaySignals(task.creative, mask);
        Set<String> saved = context.getSharedPreferences("sensor_choices", Context.MODE_PRIVATE)
                .getStringSet(key(task), null);
        if (saved != null) allowed.removeIf(signal -> !saved.contains(signal.name()));
        return Signal.overlayMask(allowed);
    }

    private Set<Signal> signals() {
        return task == null ? EnumSet.allOf(Signal.class) : task.creative.signals;
    }

    private Set<String> remembered() {
        Set<String> stored = prefs.getStringSet(key, null);
        if (stored != null) return new HashSet<>(stored);
        Set<String> initial = new HashSet<>();
        if (task == null) {
            initial.add(Signal.TILT.name());
            initial.add(Signal.LIGHT.name());
        } else {
            for (Signal s : signals()) if (!s.sensitive()) initial.add(s.name());
        }
        return initial;
    }

    void refresh() {
        Set<String> saved = remembered();
        boolean expired = false;
        boolean desktop = task != null && TaskSession.desktop && TaskSession.same(task, TaskSession.effect);
        enabled.clear();
        for (Signal s : signals()) {
            if (!s.granted(page)) {
                once.remove(s);
                expired |= saved.remove(s.name());
                continue;
            }
            boolean on = desktop && !s.sensitive() ? (TaskSession.sensorMask & (1 << s.ordinal())) != 0
                    : saved.contains(s.name()) || once.contains(s);
            if (on && s.supported(page)) enabled.add(s);
        }
        if (expired) save(saved);
    }

    private void save(Set<String> settings) {
        // An empty set is intentional; absence would turn the defaults back on.
        prefs.edit().putStringSet(key, settings).apply();
    }

    void clear() {
        once.clear();
        enabled.clear();
        save(new HashSet<>());
        changed.run();
    }

    void bind(Switch control, Signal s) {
        control.setChecked(enabled.contains(s));
        control.setOnCheckedChangeListener((button, on) -> {
            // Both taps and drags change a Switch. Ignore changes made while reflecting our own model.
            if (enabled.contains(s) == on) return;
            if (on && s.sensitive()) button.setChecked(false);
            choose(s, on);
        });
    }

    void choose(Signal s, boolean on) {
        if (!signals().contains(s) || pending != null) return;
        if (!on || !s.sensitive()) {
            update(s, on, true);
            return;
        }
        String scope = task == null ? "传感器中心" : "此特效";
        new AlertDialog.Builder(page).setTitle("开启" + s.title + "？")
                .setMessage(s.description + "。离开页面即停止采集，不保存或上传读数。\n\n"
                        + "选「开启并记住」，以后进入" + scope + "时会自动开启，可随时关掉。仅对" + scope + "生效。")
                .setNegativeButton("取消", null)
                .setNeutralButton("仅本次", (d, w) -> request(s, false))
                .setPositiveButton("开启并记住", (d, w) -> request(s, true)).show();
    }

    private void request(Signal s, boolean keep) {
        if (s.granted(page)) update(s, true, keep);
        else {
            pending = s;
            remember = keep;
            page.requestPermissions(s.permissions(), PERMISSION);
        }
    }

    void saveState(Bundle state) {
        if (pending == null) return;
        state.putString(PENDING, pending.name());
        state.putBoolean(REMEMBER, remember);
    }

    void permissionResult(int[] results) {
        Signal s = pending;
        pending = null;
        if (s == null || page.isFinishing() || results.length == 0) return;
        if (s.granted(page)) update(s, true, remember);
        else {
            String message = s == Signal.SPEED ? "读取 GPS 速度需要精确位置权限。" : s.title + "未获授权。";
            new AlertDialog.Builder(page).setTitle("暂未开启").setMessage(message + "需要时可在应用设置里授权后再开启。")
                    .setNegativeButton("知道了", null).setPositiveButton("去设置", (d, w) -> settings()).show();
        }
    }

    private void update(Signal s, boolean on, boolean keep) {
        Set<String> saved = remembered();
        if (on && keep) saved.add(s.name());
        else saved.remove(s.name());
        if (on && !keep) once.add(s);
        else once.remove(s);
        save(saved);
        if (on) enabled.add(s);
        else enabled.remove(s);
        if (!s.sensitive() && task != null && TaskSession.desktop && TaskSession.same(task, TaskSession.effect)) {
            TaskSession.desktopSensors(Signal.overlayMask(enabled));
        }
        changed.run();
    }

    void leave() {
        enabled.removeAll(once);
        once.clear();
    }

    void settings() {
        try {
            page.startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                    Uri.parse("package:" + page.getPackageName())));
        } catch (RuntimeException unavailable) {
            Toast.makeText(page, "请到系统设置中管理伊布的应用权限。", Toast.LENGTH_LONG).show();
        }
    }
}
