package ime.eevee;

import android.content.Context;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.Set;
import ime.eevee.TaskBook.Entry;

/** All transitions and UI callbacks run on the main looper. No Activity is retained by the worker. */
final class TaskSession {
    private static final Set<Runnable> listeners = new LinkedHashSet<>();
    private static ScriptRunner worker;
    static Entry running, effect, finished;
    static String output = "";
    static boolean paused, desktop;
    static int sensorMask;
    static FilterPlan filters;
    static boolean filtersPaused;

    static boolean hasOverlay() { return desktop || filters != null; }

    static void recover(Context context, OverlayCheckpoint last) {
        filters = last.plan;
        filtersPaused = last.filterPaused;
        if (last.effect != null) {
            desktop = true;
            paused = last.effectPaused;
            effect = last.effect.stamp(paused ? "桌面已暂停" : "桌面运行中");
            sensorMask = SignalChoices.recoverMask(context, effect, last.mask);
            if (EffectPrefs.installed(context)) EffectPrefs.select(context, effect, !paused);
        }
        update();
    }

    static void filters(FilterPlan plan, boolean pause) {
        filters = plan;
        filtersPaused = plan != null && pause;
        update();
    }

    static void desktopSensors(int mask) {
        if (desktop && sensorMask != mask) {
            sensorMask = mask;
            update();
        }
    }
    private static int pages, wallpapers;

    static boolean showingWallpaper() { return wallpapers > 0; }

    static void wallpaperVisible(boolean visible) {
        boolean before = showingWallpaper();
        wallpapers += visible ? 1 : -1;
        if (desktop && before != showingWallpaper()) update();
    }

    static boolean inApp() { return pages > 0; }

    static void pageVisible(boolean shown) {
        boolean before = inApp();
        pages += shown ? 1 : -1;
        if (hasOverlay() && before != inApp()) update();
    }

    static void watch(Runnable handler) { listeners.add(handler); }
    static void unwatch(Runnable handler) { listeners.remove(handler); }
    private static void update() {
        for (Runnable listener : new ArrayList<>(listeners)) listener.run();
    }

    static boolean same(Entry a, Entry b) { return a != null && b != null && a.id.equals(b.id); }
    static void clearResult() { finished = null; output = ""; }

    static void play(Context context, Entry item, boolean onDesktop) {
        play(context, item, onDesktop, 0);
    }

    static void play(Context context, Entry item, boolean onDesktop, int mask) {
        sensorMask = onDesktop ? Signal.overlayMask(Signal.overlaySignals(item.creative, mask)) : 0;
        if (effect != null && !same(effect, item)) TaskBook.save(context, false, effect.stamp("已关闭"));
        if ((onDesktop || desktop) && EffectPrefs.installed(context)) {
            if (onDesktop) EffectPrefs.select(context, item, true);
            else EffectPrefs.play(context, false);
        }
        desktop = onDesktop;
        paused = false;
        effect = item.stamp(desktop ? "桌面运行中" : "运行中");
        TaskBook.save(context, false, effect.stamp("已体验"));
        update();
    }

    static void pause(Context context, boolean value) {
        if (effect == null) return;
        paused = value;
        if (desktop && EffectPrefs.installed(context)) EffectPrefs.play(context, !value);
        effect = effect.stamp((desktop ? "桌面" : "") + (value ? "已暂停" : "运行中"));
        update();
    }

    static void closeEffect(Context context) {
        if (effect == null) return;
        TaskBook.save(context, false, effect.stamp("已关闭"));
        if (desktop && EffectPrefs.installed(context)) EffectPrefs.select(context, effect, false);
        effect = null;
        desktop = false;
        sensorMask = 0;
        paused = false;
        update();
    }

    static void stopScript() { if (worker != null) worker.cancel(); }

    static boolean run(Context context, Entry task, String input) {
        if (worker != null || task.visual()) return false;
        Context app = context.getApplicationContext();
        clearResult();
        running = task.stamp("运行中");
        worker = new ScriptRunner(app, TaskBook.PYTHON.equals(task.kind), task.script, input, (exit, text) -> {
            running = null;
            worker = null;
            output = text;
            finished = task.stamp(exit == 0 ? "已完成" : exit == -1 ? "已停止" : "退出码 " + exit);
            TaskBook.save(app, false, finished);
            update();
        });
        update();
        worker.start();
        return true;
    }
}
