package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import java.io.IOException;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;

final class TerminalWorksChecks {
    private static void check(boolean ok, String subject) {
        if (!ok) throw new AssertionError("Terminal works: " + subject);
    }

    private static TerminalWorks.Item find(Context app, int section, String id) {
        for (TerminalWorks.Item item : TerminalWorks.list(app, section)) if (item.id.equals(id)) return item;
        throw new AssertionError("Missing work " + id);
    }

    static void run(Context target) {
        Set<String> files = new HashSet<>();
        String prefix = "works_check_" + UUID.randomUUID() + "_";
        Context app = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                files.add(prefix + name);
                return super.getSharedPreferences(prefix + name, mode);
            }
        };
        try {
            check(TerminalWorks.list(app, 0).isEmpty(), "empty");
            TaskBook.Entry script = TaskBook.sample(4);
            TaskBook.Entry effect = EffectDesigns.example(0);
            TaskBook.save(app, false, script.stamp("已完成"));
            TaskBook.save(app, true, script.rename("收藏副本").stamp("已收藏"));
            TaskBook.save(app, true, effect.stamp("已收藏"));
            String html = "<html><title>试算</title><body>1+2</body></html>";
            String code = CodeBook.create(app, html);
            CodeBook.save(app, code, "{\"number\":\"PRIVATE_TEST_TAG\"}");
            MiniSpec spec = MiniSpec.parse(MiniDesign.EXAMPLES[3]);
            String mini = MiniStore.create(app, spec);
            app.getSharedPreferences("mini_apps_v1", Context.MODE_PRIVATE).edit()
                    .putString("data_" + mini, "{\"meal\":\"PRIVATE_TEST_TAG\"}").apply();
            FilterDesign recipe = FilterDesign.presets().get(0);
            app.getSharedPreferences("FilterCenterActivity", Context.MODE_PRIVATE).edit()
                    .putString("saved0", recipe.encode()).apply();

            List<TerminalWorks.Item> all = TerminalWorks.list(app, 0);
            check(all.size() == 5 && all.get(4).when == 0 && all.get(4).title.equals(recipe.title),
                    "legacy recipe, task deduplication");
            for (int i = 1; i < all.size(); i++) check(all.get(i - 1).when >= all.get(i).when, "sort");
            check(MiniStore.created(app, mini) > 0 && CodeBook.created(app, code) > 0, "created dates");
            List<TerminalWorks.Item> recent = TerminalWorks.list(app, 1);
            check(recent.size() == 1 && recent.get(0).favorite && recent.get(0).title.equals(script.title),
                    "recent snapshot");
            check(recent.get(0).shareText(app).equals(script.script), "no input or status in script");
            check(find(app, 2, "task:" + script.id).title.equals("收藏副本"), "saved snapshot");
            check(find(app, 2, "task:" + effect.id).shareText(app).equals(effect.program.source), "effect design");
            check(TerminalWorks.list(app, 2).size() == 3, "saved tasks and recipe");
            TerminalWorks.Item program = find(app, 0, "code:" + code);
            TerminalWorks.Item rule = find(app, 0, "mini:" + mini);
            check(program.shareText(app).equals(html) && rule.shareText(app).equals(spec.source), "source only");
            check(program.toggleFavorite(app) && rule.toggleFavorite(app) && TerminalWorks.list(app, 2).size() == 5,
                    "favorite programs and automations");
            find(app, 2, program.id).toggleFavorite(app);
            find(app, 2, rule.id).toggleFavorite(app);
            check(TerminalWorks.list(app, 2).size() == 3 && TerminalWorks.list(app, 0).size() == 5, "unstar keeps work");
            check(FilterBook.save(app, recipe) && FilterBook.items(app).size() == 1
                    && FilterBook.modified(app, recipe.title) > 0, "update existing recipe");
            TerminalWorks.Item filter = find(app, 2, "filter:" + recipe.title);
            check(filter.shareText(app).equals(recipe.encode()), "filter source");
            filter.toggleFavorite(app);
            check(FilterBook.items(app).isEmpty() && FilterBook.modified(app, recipe.title) == 0, "removed recipe");
            find(app, 2, "task:" + script.id).toggleFavorite(app);
            check(!find(app, 1, "task:" + script.id).favorite, "unstar keeps history");
            check(find(app, 1, "task:" + script.id).toggleFavorite(app), "favorite recent");
            TaskBook.remove(app, false, script.id);
            check(TerminalWorks.list(app, 1).isEmpty() && TerminalWorks.list(app, 0).size() == 4,
                    "remove history keeps favorite");
            check(!TerminalShare.sensitive(html) && !TerminalShare.sensitive(spec.source)
                    && TerminalShare.sensitive("export API_KEY='example'")
                    && TerminalShare.sensitive("{\"token\":\"example\"}")
                    && TerminalShare.sensitive("Authorization: Bearer example")
                    && TerminalShare.sensitive("adb pair 127.0.0.1:1234"), "sensitive text");
        } catch (IOException error) {
            throw new AssertionError(error);
        } finally {
            for (String id : MiniStore.ids(app)) MiniStore.delete(app, id);
            for (String file : files) target.deleteSharedPreferences(file);
        }
    }
}
