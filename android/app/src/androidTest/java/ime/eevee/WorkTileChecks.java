package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;

import org.json.JSONObject;

import java.util.Collections;
import java.util.HashSet;
import java.util.Set;
import java.util.UUID;

/** Isolated app preferences only. No requests to SystemUI, activity starts or command execution. */
final class WorkTileChecks {
    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }

    private static void reject(Context c, String owner, JSONObject args) {
        try { WorkTiles.plan(c, owner, args); throw new AssertionError("accepted invalid tile change"); }
        catch (IllegalArgumentException expected) { }
    }

    @SuppressWarnings("deprecation")
    static void run(Context base) throws Exception {
        check(WorkTileService.SERVICES.size() == 3, "unexpected number of work tiles");
        for (Class<?> type : WorkTileService.SERVICES) {
            ServiceInfo service = base.getPackageManager().getServiceInfo(new ComponentName(base, type), 0);
            check(service.exported && "android.permission.BIND_QUICK_SETTINGS_TILE".equals(service.permission)
                    && service.icon == R.drawable.work_tile, "tile must be bound by SystemUI");
        }
        Set<String> stores = new HashSet<>();
        String prefix = "tile_check_" + UUID.randomUUID();
        Context c = new ContextWrapper(base) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                stores.add(prefix + name);
                return base.getSharedPreferences(prefix + name, MODE_PRIVATE);
            }
        };
        try {
            bindings(c);
            automation(c);
            targets(c);
        } finally {
            for (String store : stores) {
                base.getSharedPreferences(store, Context.MODE_PRIVATE).edit().clear().commit();
                base.deleteSharedPreferences(store);
            }
        }
    }

    private static void bindings(Context c) throws Exception {
        String a = CodeBook.create(c, "<html><title>甲</title></html>");
        String b = CodeBook.create(c, "<html><title>乙</title></html>");
        reject(c, null, new JSONObject());
        reject(c, a, new JSONObject().put("action", "launch"));
        reject(c, a, new JSONObject().put("mode", "trigger"));
        reject(c, a, new JSONObject().put("mode", "filter"));
        reject(c, a, new JSONObject().put("mode", true));
        for (Object n : new Object[]{0, -1, 4, 1.5, "2", true})
            reject(c, a, new JSONObject().put("slot", n));
        WorkTiles.Change first = WorkTiles.plan(c, a, new JSONObject().put("workId", b)
                .put("label", "\n\u202e 12345678901🌙ABC"));
        check(!WorkTiles.status(c, a).getBoolean("bound"), "planning must not bind");
        check(first.apply(c), "binding failed");
        JSONObject bound = WorkTiles.status(c, a);
        check(bound.getInt("slot") == 1 && bound.getString("label").equals("12345678901🌙")
                && bound.getInt("slots") == 3 && "open".equals(bound.getString("mode")), "wrong slot, label or mode");
        check(!WorkTiles.status(c, b).getBoolean("bound") && !WorkTiles.status(c, b).toString().contains(a),
                "a work cannot target or inspect another work");
        Intent open = WorkTiles.open(c, WorkTiles.read(c, 1).id());
        check(new ComponentName(c, CodeRunActivity.class).equals(open.getComponent())
                && a.equals(open.getData().getLastPathSegment()), "wrong code target");
        JSONObject unbind = new JSONObject().put("action", "unbind");
        reject(c, b, new JSONObject().put("slot", 1));
        reject(c, b, unbind);
        reject(c, a, new JSONObject().put("slot", 2).put("action", "unbind"));
        WorkTiles.Change stale = WorkTiles.plan(c, a, unbind);
        check(WorkTiles.plan(c, a, new JSONObject().put("slot", 2)).apply(c)
                && WorkTiles.read(c, 1).empty(), "move must release old slot");
        check(WorkTiles.plan(c, b, new JSONObject()).apply(c) && !stale.apply(c), "stale dialog won");
        check(WorkTiles.status(c, b).getInt("slot") == 1, "unrelated binding lost");
        check(WorkTiles.plan(c, a, unbind).apply(c) && WorkTiles.read(c, 2).empty(), "unbind failed");
        WorkTiles.delete(c, b);
        check(WorkTiles.prefs(c).getAll().isEmpty(), "orphaned binding");
    }

    private static void automation(Context c) throws Exception {
        String source = """
                <!doctype html><html><head><meta name="eevee-runtime" content="1"><title>测试磁贴</title></head>
                <body><script type="application/eevee-automation" data-events="tile" data-actions="tile">
                ee.tile(true,'启动')
                </script></body></html>
                """;
        String id = CodeBook.create(c, source), other = CodeBook.create(c, source);
        String noTile = CodeBook.create(c, source.replace("data-events=\"tile\"", "data-events=\"power\""));
        reject(c, noTile, new JSONObject().put("mode", "trigger"));
        check(WorkTiles.display("\n\u202e完成🔋", 3).equals("完成🔋"), "sanitize state without splitting emoji");
        // A binding made before the trigger option existed must stay in launch mode.
        WorkTiles.prefs(c).edit().putString("id3", "code:" + id).putString("label3", "旧磁贴").apply();
        check(WorkTiles.read(c, 3).mode() == WorkTiles.Mode.OPEN, "legacy tile escalated");
        JSONObject trigger = new JSONObject().put("mode", "trigger").put("workId", other);
        WorkTiles.Change change = WorkTiles.plan(c, id, trigger);
        check(change.after().mode() == WorkTiles.Mode.TRIGGER && id.equals(change.after().codeId())
                && change.before().mode() == WorkTiles.Mode.OPEN, "trigger should target only caller");
        check(change.apply(c) && "trigger".equals(WorkTiles.status(c, id).getString("mode")), "trigger not saved");
        check(!WorkTiles.status(c, other).getBoolean("bound"), "trigger leaked across work ids");
        reject(c, other, new JSONObject().put("slot", 3).put("mode", "trigger"));
        check(WorkTiles.plan(c, id, new JSONObject()).apply(c)
                && WorkTiles.read(c, 3).mode() == WorkTiles.Mode.OPEN, "failed to opt out of trigger mode");
        check(WorkTiles.plan(c, id, new JSONObject().put("action", "unbind")).apply(c)
                && WorkTiles.prefs(c).getAll().isEmpty(), "stale trigger configuration");
    }

    private static void targets(Context c) {
        check(WorkTiles.open(c, "") == null && WorkTiles.open(c, "code:missing") == null
                && WorkTiles.open(c, "mini:missing") == null && WorkTiles.open(c, "intent:launch") == null,
                "missing or unrelated targets");
        TaskBook.Entry script = TaskBook.sample(4);
        check(TaskBook.save(c, true, script) && TaskBook.save(c, false, script), "fixture task");
        WorkTiles.Binding entry = new WorkTiles.Binding(1, "task:" + script.id, script.title);
        check(entry.direct(c) == null, "script got immediate execution");
        check(new WorkTiles.Change(WorkTiles.read(c, 1), entry, null).apply(c), "bind task");
        Intent preview = WorkTiles.open(c, entry.id());
        check(new ComponentName(c, TaskDetailActivity.class).equals(preview.getComponent())
                && preview.hasExtra("task"), "scripts must open in preview");
        TaskBook.remove(c, false, script.id);
        check(WorkTiles.read(c, 1).equals(entry), "task still favorited");
        TaskBook.remove(c, true, script.id);
        check(WorkTiles.read(c, 1).empty() && WorkTiles.open(c, entry.id()) == null, "deleted task remained");
        FilterDesign design = new FilterDesign("清晨", 70, Collections.singletonList(FilterDesign.defaultLayer("tint")));
        check(FilterBook.save(c, design), "fixture filter");
        WorkTiles.Binding filter = new WorkTiles.Binding(2, "filter:" + design.title, design.title);
        check(new WorkTiles.Change(WorkTiles.read(c, 2), filter, null).apply(c), "bind filter");
        Intent color = WorkTiles.open(c, filter.id());
        check(new ComponentName(c, FilterCenterActivity.class).equals(color.getComponent())
                && design.title.equals(color.getStringExtra("savedFilter")), "wrong filter target");
        WorkTiles.Binding direct = filter.direct(c);
        check(direct != null && direct.mode() == WorkTiles.Mode.FILTER, "missing overlay filter toggle");
        FilterPlan plain = new FilterPlan(design, null, 0, 1, 0);
        check(TileFilter.matches(direct, plain) && !TileFilter.matches(filter, plain), "filter toggle opt-in");
        check(!TileFilter.matches(direct, new FilterPlan(design, design, 0, 1, 0))
                && !TileFilter.matches(direct, new FilterPlan(design, null, 0, 1, 2)), "scheduled/blur filter matched");
        WorkTiles.Change planned = new WorkTiles.Change(filter, direct, filter);
        FilterDesign changed = new FilterDesign(design.title, 55, design.layers);
        check(FilterBook.save(c, changed) && !planned.apply(c), "changed filter accepted under old consent");
        check(!TileFilter.matches(direct, new FilterPlan(changed, null, 0, 1, 0)), "filter matched by title alone");
        WorkTiles.Binding current = filter.direct(c);
        check(new WorkTiles.Change(filter, current, filter).apply(c) && WorkTiles.read(c, 2).equals(current),
                "filter toggle not persisted");
        FilterDesign enhanced = changed.withTone(new SystemTone(0, 0, null, 0));
        check(FilterBook.save(c, enhanced) && filter.direct(c) == null
                && !TileFilter.matches(current, new FilterPlan(enhanced, null, 0, 1, 0)), "ADB toggle allowed");
        FilterBook.remove(c, design.title);
        check(WorkTiles.read(c, 2).empty() && WorkTiles.prefs(c).getAll().isEmpty(), "deleted filter remained");
    }
}
