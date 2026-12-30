package ime.eevee;

import android.content.Context;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;

/** The foreground service owns sessions, never persisted background execution grants. */
final class ProgramTasks {
    private final Context app;
    private final Runnable changed;
    private final LinkedHashMap<String,ProgramWindows> tasks = new LinkedHashMap<>();
    private BeatSpectrum analyzer;

    ProgramTasks(Context app, Runnable changed) {
        this.app = app;
        this.changed = changed;
    }

    List<ProgramWindows> all() { return new ArrayList<>(tasks.values()); }
    ProgramWindows find(String id) { return tasks.get(id); }
    boolean empty() { return tasks.isEmpty(); }
    boolean listening() { return analyzer != null; }

    void add(String id, String code, int sensors, boolean music) {
        if (find(id) == null && tasks.size() >= 2) {
            Toast.makeText(app, "最多同时运行两个自由窗口程序，请先停止一个", Toast.LENGTH_LONG).show();
            return;
        }
        remove(id);
        ProgramWindows job = new ProgramWindows(app, id, code, sensors, music, error -> {
            if (!error.isEmpty()) Toast.makeText(app, "窗口已停止 · " + error, Toast.LENGTH_LONG).show();
            remove(id);
            changed.run();
        }, changed);
        tasks.put(id, job);
    }

    void show(boolean visible) {
        for (ProgramWindows job : all()) {
            try {
                if (visible) job.show();
                else job.hide();
            } catch (RuntimeException failure) {
                remove(job.id);
                Toast.makeText(app, "无法显示程序窗口，请检查悬浮窗权限", Toast.LENGTH_LONG).show();
            }
        }
        syncMusic();
    }

    void remove(String id) {
        ProgramWindows old = tasks.remove(id);
        if (old != null) old.hide();
        syncMusic();
    }

    void clear() {
        for (ProgramWindows job : all()) job.hide();
        tasks.clear();
        syncMusic();
    }

    private void syncMusic() {
        boolean enabled = false;
        for (ProgramWindows job : tasks.values()) enabled |= job.visible() && job.music;
        if (enabled && analyzer == null) {
            analyzer = new BeatSpectrum(app, sample -> {
                for (ProgramWindows job : tasks.values()) job.music(sample);
            });
            analyzer.start();
        } else if (!enabled && analyzer != null) {
            analyzer.close();
            analyzer = null;
        }
    }
}
