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
    static final String[] NAMES = {"窗沿接雨", "指尖光影", "彩虹粒子", "指尖扫雪", "名单计数", "数字统计"};
    static final String[] HINTS = {"拖动木槽接雨滴", "移动光源，看投影", "轻扫绽开彩色星轨", "拂去屏幕底部的积雪", "合并同名，统计次数", "计算总和与平均数"};
    static final String[] SCRIPTS = {
        "grep -v '^[[:space:]]*$' | sort | uniq -c | sort -rn",
        "import sys, statistics\nvalues = [float(s) for s in sys.stdin.read().split()]\n"
                + "if values:\n    print('总和', sum(values))\n    print('平均数', statistics.mean(values))\n"
                + "else:\n    print('请先输入数字')"
    };
    static final String[] INPUTS = {"小林\n小张\n小林\n小陈\n小张\n小林\n", "12  18  30  40"};

    static final class Entry {
        final String id, title, kind, script, status;
        final int sample;
        final long when;
        final float speed, intensity, wind;

        private Entry(String id, String title, String kind, int sample, String script, String status,
                      long when, float speed, float intensity, float wind) {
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
        }

        boolean visual() { return EFFECT.equals(kind); }

        Entry stamp(String state) {
            return new Entry(id, title, kind, sample, script, state, System.currentTimeMillis(), speed, intensity, wind);
        }

        Entry rename(String name) {
            return new Entry(id, name, kind, sample, script, status, when, speed, intensity, wind);
        }

        Entry tune(float rate, float amount, float breeze) {
            return new Entry(id, title, kind, sample, script, status, when, rate, amount, sample == 1 ? 0 : breeze);
        }

        Entry variant() {
            return new Entry(UUID.randomUUID().toString(), TaskRequests.title(title) + " · 新版",
                    kind, sample, script, "待运行", 0, speed, intensity, wind);
        }

        Entry edit(String name, String language, String body) {
            if (kind.equals(language) && script.equals(body)) return rename(name);
            return draft(name, language, body);
        }

        String encode() {
            try {
                return new JSONObject().put("id", id).put("title", title).put("kind", kind)
                        .put("sample", sample).put("script", script).put("status", status)
                        .put("when", when).put("speed", speed).put("intensity", intensity).put("wind", wind).toString();
            } catch (JSONException invalid) { throw new IllegalArgumentException(invalid); }
        }

        static Entry decode(String data) {
            if (data == null) return null;
            try {
                JSONObject item = new JSONObject(data);
                int n = item.getInt("sample");
                String kind = item.getString("kind");
                if (n < -1 || n >= NAMES.length || EFFECT.equals(kind) != (n >= 0 && n < 4)
                        || !(EFFECT.equals(kind) || PYTHON.equals(kind) || SHELL.equals(kind))) return null;
                float rate = (float)item.optDouble("speed", 1);
                float amount = (float)item.optDouble("intensity", 1);
                float breeze = (float)item.optDouble("wind", 0);
                if (!(rate >= .5f && rate <= 2 && amount >= .5f && amount <= 2 && Math.abs(breeze) <= 1)) return null;
                return new Entry(item.getString("id"), item.getString("title"), kind, n,
                        item.getString("script"), item.getString("status"), item.getLong("when"),
                        rate, amount, breeze);
            } catch (JSONException invalid) { return null; }
        }
    }

    static Entry draft(String title, String kind, String script) {
        return new Entry(UUID.randomUUID().toString(), title, kind, -1, script, "待运行", 0, 1, 1, 0);
    }

    static Entry sample(int n) {
        return new Entry("sample-" + n, NAMES[n], n < 4 ? EFFECT : n == 4 ? SHELL : PYTHON,
                n, n < 4 ? "" : SCRIPTS[n - 4], "待运行", 0, 1, 1, 0);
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

    static List<Entry> items(Context context, boolean saved) {
        ArrayList<Entry> entries = new ArrayList<>();
        try {
            JSONArray rows = new JSONArray(storage(context).getString(key(saved), "[]"));
            for (int i = 0; i < rows.length(); i++) {
                Entry task = Entry.decode(rows.optString(i));
                if (task != null) entries.add(task);
            }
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

    static boolean save(Context context, boolean saved, Entry task) {
        List<Entry> list = items(context, saved);
        list.removeIf(t -> t.id.equals(task.id));
        if (saved && list.size() >= LIMIT) return false;
        list.add(0, task);
        write(context, saved, list);
        return true;
    }

    static void remove(Context context, boolean saved, String id) {
        List<Entry> list = items(context, saved);
        list.removeIf(t -> t.id.equals(id));
        write(context, saved, list);
    }

    static void clearRecent(Context context) {
        storage(context).edit().remove(key(false)).apply();
        TaskSession.clearResult();
    }

    private static void write(Context context, boolean saved, List<Entry> list) {
        JSONArray rows = new JSONArray();
        for (int n = 0; n < Math.min(LIMIT, list.size()); n++) rows.put(list.get(n).encode());
        storage(context).edit().putString(key(saved), rows.toString()).apply();
    }
}
