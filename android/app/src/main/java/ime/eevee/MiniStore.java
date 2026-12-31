package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.os.Handler;
import android.os.Looper;

import java.io.IOException;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.UUID;

/** UI, services and widget callbacks run on the main thread in the same app process. */
final class MiniStore {
    private static final Map<String, MiniState> live = new HashMap<>();
    private static final Map<String, MiniSpec> documents = new HashMap<>();
    private static final Set<Runnable> listeners = new LinkedHashSet<>();
    private static final Set<String> queued = new LinkedHashSet<>();
    private static final Handler UI = new Handler(Looper.getMainLooper());

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("mini_apps_v1", Context.MODE_PRIVATE);
    }

    static void watch(Runnable r) { listeners.add(r); }
    static void unwatch(Runnable r) { listeners.remove(r); }

    static List<String> ids(Context c) {
        List<String> ids = new ArrayList<>();
        for (String id : prefs(c).getString("index", "").split(",")) {
            if (load(c, id) != null && !ids.contains(id)) ids.add(id);
        }
        return ids;
    }

    static MiniSpec load(Context c, String id) {
        if (id == null || !id.matches("[a-f0-9]{32}")) return null;
        MiniSpec spec = documents.get(id);
        if (spec != null) return spec;
        String body = prefs(c).getString("doc_" + id, null);
        if (body == null) return null;
        try {
            spec = MiniSpec.parse(body);
            documents.put(id, spec);
            return spec;
        } catch (IOException invalid) { return null; }
    }

    static String create(Context c, MiniSpec spec) throws IOException {
        List<String> list = ids(c);
        if (list.size() >= 40) throw new IOException("已保存 40 个小应用，请先删除不需要的作品");
        String id = UUID.randomUUID().toString().replace("-", "");
        list.add(0, id);
        prefs(c).edit().putString("index", String.join(",", list)).putString("doc_" + id, spec.source)
                .putLong("created_" + id, System.currentTimeMillis()).apply();
        documents.put(id, spec);
        notifyChanged();
        return id;
    }

    static long created(Context c, String id) { return prefs(c).getLong("created_" + id, 0); }

    static boolean favorite(Context c, String id) { return prefs(c).getBoolean("favorite_" + id, false); }

    static void favorite(Context c, String id, boolean value) {
        if (load(c, id) != null) prefs(c).edit().putBoolean("favorite_" + id, value).apply();
    }

    static MiniState state(Context c, String id) {
        MiniSpec spec = load(c, id);
        if (spec == null) return null;
        MiniState existing = live.get(id);
        if (existing != null) return existing;
        MiniState state = new MiniState(c, spec, prefs(c).getString("data_" + id, null));
        live.put(id, state);
        return state;
    }

    static void saveState(Context c, String id, MiniState state) {
        if (state == null || live.get(id) != state) return;
        prefs(c).edit().putString("data_" + id, state.encode()).apply();
        notifyChanged();
        // Batch rapid input into one launcher update per frame group.
        Context app = c.getApplicationContext();
        if (queued.add(id)) UI.postDelayed(() -> flush(app, id), 160);
    }

    static void flush(Context c, String id) {
        if (queued.remove(id)) MiniWidget.refresh(c, id);
    }

    static void delete(Context c, String id) {
        List<String> list = ids(c);
        if (!list.remove(id)) return;
        MiniService.stopRule(c, id);
        if (id.equals(MiniService.active(false))) MiniService.stop(c, false);
        prefs(c).edit().putString("index", String.join(",", list)).remove("doc_" + id).remove("data_" + id)
                .remove("created_" + id).remove("favorite_" + id).apply();
        WorkTiles.delete(c,"mini:"+id);
        live.remove(id);
        documents.remove(id);
        queued.remove(id);
        notifyChanged();
        MiniWidget.refresh(c, id);
        MiniRunActivity.disableShortcut(c, id);
    }

    private static void notifyChanged() {
        for (Runnable r : new ArrayList<>(listeners)) r.run();
    }
}
