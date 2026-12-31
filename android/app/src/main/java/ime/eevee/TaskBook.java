package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.UUID;

/** Recent tasks and explicit favorites. Never serialize stdin, output, or conversations. */
final class TaskBook {
    static final int LIMIT = 24;
    static final String SHELL = "Shell", PYTHON = "Python", EFFECT = "触控特效";
    static final String PROGRAM = "自定义特效";
    static final String CREATIVE = "自由特效";
    static final String[] NAMES = {"窗沿接雨", "指尖光影", "彩虹粒子", "指尖扫雪", "名单计数", "数字统计"};
    static final String[] HINTS = {"拖动木槽接雨滴", "移动光源，看投影", "轻扫绽开彩色星轨", "拂去屏幕底部的积雪", "合并同名，统计次数", "计算总和与平均数"};
    static final String[] SCRIPTS = {
        "grep -v '^[[:space:]]*$' | sort | uniq -c | sort -rn",
        "import sys, statistics\nvalues = [float(s) for s in sys.stdin.read().split()]\n"
                + "if values:\n    print('总和', sum(values))\n    print('平均数', statistics.mean(values))\n"
                + "else:\n    print('请先输入数字')"
    };
    static final String[] INPUTS = {"小林\n小张\n小林\n小陈\n小张\n小林\n", "12  18  30  40"};

    static final class Entry implements EffectView.Scene {
        final String id, title, kind, script, status;
        final int sample;
        final EffectProgram program;
        final CreativeProgram creative;
        final long when;
        final float speed, intensity, wind;
        private volatile String quoted;

        private Entry(String id, String title, String kind, int sample, String script, String status,
                      long when, float speed, float intensity, float wind, EffectProgram program, CreativeProgram creative) {
            this.id = id;
            this.title = title;
            this.kind = kind;
            this.sample = sample;
            this.script = script;
            this.status = status;
            this.when = when;
            this.speed = speed;
            this.intensity = intensity;
            this.wind = wind;
            this.program = program;
            this.creative = creative;
        }

        boolean nativeVisual() { return program != null || EFFECT.equals(kind); }

        boolean visual() { return creative != null || nativeVisual(); }
        boolean hasIntensity() { return creative == null || creative.usesIntensity(); }
        boolean hasWind() { return sample != 1 && (creative == null || creative.usesWind()); }

        @Override public int sample() { return sample; }
        @Override public EffectProgram program() { return program; }
        @Override public String hint() {
            if (creative != null) {
                for (CreativeExample sample : CreativeExample.values()) {
                    if (id.equals("fx-" + sample.key)) return sample.hint;
                }
                return ("webgl2".equals(creative.engine) ? "WebGL 2" : "webgl".equals(creative.engine) ? "WebGL" : "Canvas 2D") + " · 自由绘制";
            }
            return program == null ? HINTS[sample] : program.layers.length + " 层 · " + EffectDesigns.interaction(program);
        }

        Entry stamp(String state) {
            return new Entry(id, title, kind, sample, script, state, System.currentTimeMillis(), speed, intensity, wind, program, creative);
        }

        Entry rename(String name) {
            return new Entry(id, name, kind, sample, script, status, when, speed, intensity, wind, program, creative);
        }

        Entry tune(float rate, float amount, float breeze) {
            return new Entry(id, title, kind, sample, script, status, when, rate, amount, sample == 1 ? 0 : breeze, program, creative);
        }

        Entry variant() {
            return new Entry(UUID.randomUUID().toString(), TaskRequests.title(title) + " · 新版",
                    kind, sample, script, "待运行", 0, speed, intensity, wind, program, creative);
        }

        Entry edit(String name, String language, String body) {
            if (kind.equals(language) && script.equals(body)) return rename(name);
            return draft(name, language, body);
        }

        String encode() {
            try {
                return new JSONObject().put("id", id).put("title", title).put("kind", kind)
                        .put("program", program == null ? null : program.source)
                        .put("creative", creative == null ? null : creative.format())
                        .put("sample", sample).put("script", script).put("status", status)
                        .put("when", when).put("speed", speed).put("intensity", intensity).put("wind", wind).toString();
            } catch (JSONException invalid) { throw new IllegalArgumentException(invalid); }
        }

        // The outer array contains JSON strings. Reuse the escaped form for
        // unchanged, validated entries when a different task changes state.
        private String quoted() {
            if (quoted == null) quoted = JSONObject.quote(encode());
            return quoted;
        }

        static Entry decode(String data) {
            return decode(data, null);
        }

        private static Entry decode(String data, CreativeProgram validated) {
            if (data == null) return null;
            try {
                JSONObject item = new JSONObject(data);
                int n = item.getInt("sample");
                String kind = item.getString("kind");
                EffectProgram program = null;
                CreativeProgram creative = null;
                if (item.has("creative") != CREATIVE.equals(kind)) return null;
                if (CREATIVE.equals(kind)) {
                    if (n != -1 || !item.getString("script").isEmpty() || item.has("program")
                            || !(item.opt("creative") instanceof String source)) return null;
                    // A status/tuning change does not require another full sensor
                    // scan of a previously validated, immutable program.
                    creative = validated != null && source.indexOf('\r') < 0 && source.equals(validated.format())
                            ? validated : CreativeProgram.parse(source);
                } else if (PROGRAM.equals(kind)) {
                    if (n != -1 || !item.getString("script").isEmpty()) return null;
                    program = EffectDesigns.restore(item.getString("program"));
                } else if (item.has("program") || n < -1 || n >= NAMES.length || EFFECT.equals(kind) != (n >= 0 && n < 4)
                        || !(EFFECT.equals(kind) || PYTHON.equals(kind) || SHELL.equals(kind))) return null;
                float rate = (float)item.optDouble("speed", 1);
                float amount = (float)item.optDouble("intensity", 1);
                float breeze = (float)item.optDouble("wind", 0);
                if (!(rate >= .5f && rate <= 2 && amount >= .5f && amount <= 2 && Math.abs(breeze) <= 1)) return null;
                return new Entry(item.getString("id"), item.getString("title"), kind, n,
                        item.getString("script"), item.getString("status"), item.getLong("when"),
                        rate, amount, breeze, program, creative);
            } catch (JSONException | java.io.IOException invalid) { return null; }
        }
    }

    static Entry draft(String title, String kind, String script) {
        return new Entry(UUID.randomUUID().toString(), title, kind, -1, script, "待运行", 0, 1, 1, 0, null, null);
    }

    static Entry creative(CreativeProgram creative) {
        return creative(UUID.randomUUID().toString(), creative);
    }

    static Entry creative(String id, CreativeProgram creative) {
        return new Entry(id, creative.title, CREATIVE, -1, "", "待运行", 0, 1, 1, 0, null, creative);
    }

    static Entry design(EffectProgram program) {
        return new Entry(UUID.randomUUID().toString(), program.title, PROGRAM, -1, "", "待运行", 0, 1, 1, 0, program, null);
    }

    static Entry preset(EffectProgram program, int index) {
        return new Entry("design-" + index, program.title, PROGRAM, -1, "", "待运行", 0, 1, 1, 0, program, null);
    }

    static Entry sample(int n) {
        return new Entry("sample-" + n, NAMES[n], n < 4 ? EFFECT : n == 4 ? SHELL : PYTHON,
                n, n < 4 ? "" : SCRIPTS[n - 4], "待运行", 0, 1, 1, 0, null, null);
    }

    /** Only resolve explicit example requests. Never silently swap an arbitrary task for a sample. */
    static int match(String command) {
        String words = command.trim().replaceAll("[<>＜＞。！!？?\\s]", "");
        for (int n = 0; n < NAMES.length; n++) if (NAMES[n].equals(words)) return n;
        words = words.replaceFirst("^(请)?(帮我|我想|我要)?(在|让)?(手机|屏幕)?(上)?", "");
        switch (words) {
            case "下雨": case "接雨": case "下场雨": case "下雨吧": return 0;
            case "鼠标光影": case "移动光源": return 1;
            case "放烟花": case "彩虹粒子": return 2;
            case "下雪": case "扫雪": case "鼠标扫雪": return 3;
            case "统计名单": case "名单计数": return 4;
            case "统计数字": case "计算平均数": return 5;
            default: return -1;
        }
    }

    private static SharedPreferences storage(Context context) {
        return context.getSharedPreferences("terminal_tasks_v1", Context.MODE_PRIVATE);
    }

    private static String key(boolean saved) { return saved ? "saved" : "recent"; }

    // Keep one bounded snapshot per list. Compare the actual preference value on
    // each read, including after restore, migration, or an external clear.
    private static final class History {
        final String raw;
        final List<Entry> entries;

        History(String raw, List<Entry> entries) {
            this.raw = raw;
            this.entries = new ArrayList<>(entries);
        }
    }

    private static volatile History favorites, recent;

    private static void remember(boolean saved, History history) {
        if (saved) favorites = history;
        else recent = history;
    }

    static List<Entry> items(Context context, boolean saved) {
        String raw;
        try { raw = storage(context).getString(key(saved), "[]"); }
        catch (ClassCastException invalid) { raw = "[]"; }
        History history = saved ? favorites : recent;
        if (history != null && history.raw.equals(raw)) return new ArrayList<>(history.entries);
        ArrayList<Entry> entries = new ArrayList<>();
        try {
            JSONArray rows = new JSONArray(raw);
            for (int i = 0; i < rows.length() && entries.size() < LIMIT; i++) {
                Entry task = Entry.decode(rows.optString(i));
                if (task != null) entries.add(task);
            }
            remember(saved, new History(raw, entries));
        } catch (JSONException ignored) { /* Invalid local data should not prevent startup. */ }
        return entries;
    }

    static Entry latest(Context context) {
        if (TaskSession.running != null) return TaskSession.running;
        if (TaskSession.effect != null) return TaskSession.effect;
        List<Entry> list = items(context, false);
        return list.isEmpty() ? null : list.get(0);
    }

    static Entry lookup(Context context, boolean saved, String id) {
        for (Entry task : items(context, saved)) if (task.id.equals(id)) return task;
        return null;
    }

    static synchronized boolean save(Context context, boolean saved, Entry task) {
        List<Entry> list = items(context, saved);
        list.removeIf(t -> t.id.equals(task.id));
        if (saved && list.size() >= LIMIT) return false;
        // The new entry must pass the same validation and legacy upgrades as a cold read.
        Entry checked = Entry.decode(task.encode(), task.creative);
        if (checked == null) return false;
        list.add(0, checked);
        boolean evict=list.size() > LIMIT;
        if (evict) list.remove(LIMIT);
        write(context, saved, list);
        if (evict) WorkTiles.pruneTasks(context);
        return true;
    }

    static synchronized void remove(Context context, boolean saved, String id) {
        List<Entry> list = items(context, saved);
        list.removeIf(t -> t.id.equals(id));
        write(context, saved, list);
        WorkTiles.pruneTasks(context);
    }

    static synchronized void clearRecent(Context context) {
        storage(context).edit().remove(key(false)).apply();
        recent = null;
        WorkTiles.pruneTasks(context);
        TaskSession.clearResult();
    }

    private static void write(Context context, boolean saved, List<Entry> list) {
        StringBuilder rows = new StringBuilder("[");
        for (Entry entry : list) {
            if (rows.length() > 1) rows.append(',');
            rows.append(entry.quoted());
        }
        String raw = rows.append(']').toString();
        storage(context).edit().putString(key(saved), raw).apply();
        remember(saved, new History(raw, list));
    }
}
