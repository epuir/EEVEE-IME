package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;
import java.io.IOException;
import ime.eevee.TaskBook.Entry;

final class TaskChecks {
    private static void require(boolean ok, String what) {
        if (!ok) throw new AssertionError(what);
    }

    static void run(Context target) throws Exception {
        require(TaskBook.match(" <让屏幕下雨> ") == 0, "desktop request");
        require(TaskBook.match("＜我想让屏幕下雪！＞") == 3, "snow alias");
        require(TaskBook.match("请分析下雨的原因") < 0, "no partial match");
        for (int i = 0; i < TaskBook.NAMES.length; ++i) {
            Entry sample = TaskBook.sample(i);
            Entry copy = Entry.decode(sample.encode());
            require(copy != null && copy.sample == i && copy.visual() == (i < 4)
                    && copy.script.equals(sample.script) && TaskBook.match(copy.title) == i, "sample " + i);
        }
        require(Entry.decode("broken") == null, "malformed task");
        Entry base = TaskBook.sample(0).tune(1.2f, 1, .2f);
        Entry variant = EffectChanges.offline(base, "密一点，速度保持不变");
        require(!TaskSession.same(base, variant) && variant.intensity == 1.5f
                && variant.speed == 1.2f && base.intensity == 1, "offline revision");
        Entry wind = EffectChanges.parse(base, "{\"speed\":2,\"intensity\":1,\"wind\":-6}");
        require(wind.wind == -.6f && !TaskSession.same(wind, base), "effect parameters");
        try {
            EffectChanges.parse(base, "{\"speed\":3,\"intensity\":1,\"wind\":1}");
            throw new AssertionError("unsafe parameter");
        } catch (IOException expected) { /* invalid */ }
        Entry py = TaskRequests.parse("\u0060\u0060\u0060python\nprint(1)\n\u0060\u0060\u0060", "demo");
        require(py.script.equals("print(1)") && py.kind.equals(TaskBook.PYTHON), "fenced python");
        Entry shell = TaskRequests.parse("Shell\r\necho ok", "new task");
        require(!TaskSession.same(shell, shell.edit("update", shell.kind, "echo 2")), "edits keep original");
        require(TaskSession.same(shell, shell.rename("renamed")), "rename keeps identity");
        require(TaskRequests.prompt("check", shell, true).contains("echo ok"), "attach original script");
        require(!TaskRequests.prompt("check", null, true).contains("echo ok"), "no unrelated script");
        for (String invalid : new String[]{"", "Python\n", "text\nsomething", "无法执行\nunsupported", "sh\nabc\u0000!"}) {
            try {
                TaskRequests.parse(invalid, "test");
                throw new AssertionError("invalid script accepted");
            } catch (IOException expected) { /* invalid */ }
        }

        Context isolated = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                return super.getSharedPreferences("device_checks_" + name, mode);
            }
        };
        SharedPreferences prefs = isolated.getSharedPreferences("terminal_tasks_v1", Context.MODE_PRIVATE);
        prefs.edit().clear().commit();
        try {
            TaskBook.save(isolated, true, base);
            TaskBook.save(isolated, true, variant);
            TaskBook.save(isolated, true, variant);
            require(TaskBook.items(isolated, true).size() == 2, "deduplicate favorites");
            Entry saved = TaskBook.lookup(isolated, true, variant.id);
            require(saved.speed == base.speed && saved.intensity == 1.5f && saved.wind == .2f, "preserve tuning");
            for (int i = 0; i < 26; ++i) {
                Entry task = TaskBook.draft("row " + i, TaskBook.SHELL, "echo " + i);
                TaskBook.save(isolated, false, task);
                require(TaskBook.save(isolated, true, task) == (i < TaskBook.LIMIT - 2), "protect favorites");
            }
            require(TaskBook.items(isolated, false).size() == TaskBook.LIMIT
                    && "row 25".equals(TaskBook.latest(isolated).title), "recent ordering and limit");
            TaskBook.clearRecent(isolated);
            require(TaskBook.latest(isolated) == null && TaskBook.lookup(isolated, true, base.id) != null,
                    "clear preserves favorites");
        } finally {
            prefs.edit().clear().commit();
        }
    }
}
