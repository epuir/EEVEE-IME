package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.HashSet;
import java.util.List;
import java.util.Set;

import static ime.eevee.DesktopTask.*;

/** Exercise upgrades and edits in disposable stores, without changing the actual HOME role. */
final class DesktopStackChecks {
    static void run(Context target) {
        String suffix = "_stack_test_" + System.nanoTime();
        Set<String> files = new HashSet<>();
        Context c = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                files.add(name + suffix);
                return target.getSharedPreferences(name + suffix, mode);
            }
        };
        try {
            SharedPreferences s = c.getSharedPreferences("desktop_task", Context.MODE_PRIVATE);
            String base = work(c, "base"), a = work(c, "a"), b = work(c, "b"), d = work(c, "d");
            String next = work(c, "revision"), extra = work(c, "extra");
            s.edit().putString("id", base).putString("mode", LIVE).putBoolean("tilt", true)
                    .putBoolean("paused", true).putString("issue", "legacy").apply();
            apply(c, a, OFF, false, true);
            apply(c, b, DEMO, true, true);
            DesktopTask old = get(c);
            check(old != null && !old.layer && old.id.equals(base) && old.paused && old.tilt
                    && LIVE.equals(old.mode) && old.issue.equals("legacy"), "legacy state");
            assertOrder(c, base, a, b);
            find(c, a).pause(c, true, "error");
            apply(c, b, OFF, false, true);
            check(layerCount(c) == 2 && find(c, a).paused && !find(c, b).paused
                    && !find(c, b).tilt && OFF.equals(find(c, b).mode), "independent updates");
            raise(c, a);
            apply(c, d, DEMO, false, true);
            assertOrder(c, base, b, a, d);
            DesktopTask draft = new DesktopTask(null,CodeBook.load(c,next),DEMO,false,true);
            List<DesktopTask> preview = compose(all(c),draft,a);
            check(preview.size()==3 && preview.get(0).id.equals(b) && preview.get(1)==draft
                    && preview.get(2).id.equals(d), "edit paused feature in place");
            DesktopTask scene = new DesktopTask(null,CodeBook.load(c,next),OFF,false,false);
            preview = compose(all(c),scene,null);
            check(preview.size()==3 && preview.get(0)==scene && preview.get(1).id.equals(b)
                    && preview.get(2).id.equals(d), "scene preview retains active features");
            check(layerBudget(512, 12L << 30, false) > layerBudget(128, 4L << 30, false)
                    && layerBudget(512, 12L << 30, true) == 3, "capacity follows memory class");
            stage(c, extra, OFF, false, true);
            apply(c, extra, OFF, false, true);
            assertOrder(c, base, b, a, d, extra);
            check(runningLayers(all(c)) == 3 && find(c,a).paused, "pause releases a slot without removal");
            stop(c, extra);
            reject(() -> apply(c, next, OFF, false, true, base));
            reject(() -> apply(c, b, OFF, false, true, a));
            reject(() -> apply(c, base, OFF, false, true, a));
            assertOrder(c, base, b, a, d);

            stage(c, next, DEMO, true, true, a);
            check(!finishChoice(c, extra) && s.contains("pendingId"), "unrelated preview");
            s.edit().putLong("pendingSince", 0).apply();
            check(!finishChoice(c, next) && !s.contains("pendingId"), "expired choice");
            assertOrder(c, base, b, a, d);
            apply(c, next, DEMO, true, true, a);
            assertOrder(c, base, b, next, d);
            reject(() -> apply(c, extra, OFF, false, true, a));
            check(find(c, a) == null && find(c, next).tilt && !find(c, next).paused
                    && find(c, next).issue.isEmpty() && CodeBook.load(c, a) != null, "replace in place");
            apply(c, a, OFF, false);
            assertOrder(c, a, b, next, d);
            old.pause(c, true, "stale");
            check(!get(c).paused && get(c).issue.isEmpty(), "base replacement");

            find(c, b).pause(c, true, "bad frame");
            stage(c, extra, DEMO, false, true, next);
            pauseAll(c);
            check(!finishChoice(c, extra), "recovery cancels pending replacement");
            for (DesktopTask t : all(c)) check(t.paused, "pause all");
            check(find(c, b).issue.equals("bad frame"), "retain failing work");
            find(c, next).pause(c, false, "");
            check(!find(c, next).paused && get(c).paused, "resume one");
            stop(c, a);
            assertOrder(c, b, next, d);
            check(get(c) == null, "native grid with layers only");
            stage(c, extra, DEMO, false, true, next);
            stop(c, next);
            check(!finishChoice(c, extra) && find(c, extra) == null, "removed target stays removed");
            stage(c, extra, DEMO, true, true);
            boolean home = isHome(c);
            check(finishChoice(c, extra) == home && !finishChoice(c, extra), "consume role response once");
            if (home) {
                assertOrder(c, b, d, extra);
                check(find(c, extra).layer && find(c, extra).tilt, "stage preserves role");
                stop(c, extra);
            }
            apply(c, d, DEMO, false);
            assertOrder(c, d, b);
            apply(c, d, OFF, false, true);
            assertOrder(c, b, d);
            check(get(c) == null && layerCount(c) == 2, "role change keeps unique id");
            c.getSharedPreferences("code_works_v1", Context.MODE_PRIVATE).edit().remove("html_" + b).apply();
            assertOrder(c, d);
            reject(() -> apply(c, b, OFF, false, true));
            stop(c, d);
            assertOrder(c);
            int budget = layerBudget(c);
            if (budget <= 24) {
                for (int i = 0; i < budget; i++) apply(c, work(c, "test" + i), OFF, false, true);
                reject(() -> apply(c, extra, OFF, false, true));
                reject(() -> stage(c, extra, OFF, false, true));
                DesktopTask first = all(c).get(0);
                first.pause(c, true, "");
                apply(c, extra, OFF, false, true);
                reject(() -> apply(c, next, OFF, false, true, first.id));
                apply(c, next, OFF, false, true, extra);
                check(runningLayers(all(c)) == budget && layerCount(c) == budget + 1,
                        "replacement counts only running features");
            }
        } catch (IOException problem) {
            throw new AssertionError(problem);
        } finally {
            for (String file : files) target.deleteSharedPreferences(file);
        }
    }

    private static String work(Context c, String title) throws IOException {
        return CodeBook.create(c, "<html><title>" + title + "</title><script>ee.onDesktop(f=>[])</script></html>");
    }

    private static void assertOrder(Context c, String... ids) {
        List<DesktopTask> items = all(c);
        check(items.size() == ids.length, "stack size");
        for (int i = 0; i < ids.length; i++) check(ids[i].equals(items.get(i).id), "order at " + i);
    }

    private static void reject(Runnable invalid) {
        try { invalid.run(); }
        catch (IllegalArgumentException expected) { return; }
        throw new AssertionError("invalid edit accepted");
    }

    private static void check(boolean value, String message) {
        if (!value) throw new AssertionError("desktop stack: " + message);
    }
}
