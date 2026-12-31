package ime.eevee;

import android.app.Instrumentation;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.SharedPreferences;
import android.view.View;
import android.widget.EditText;
import org.json.JSONObject;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import ime.eevee.TaskBook.Entry;

final class EffectFlowChecks {
    static void run(Context target) throws Exception {
        for (String gray : new String[]{"我想让屏幕变成灰色", "屏幕变灰", "请把手机调成黑白模式！", "开启灰度", "全局灰阶"}) {
            check(ScreenColors.matches(gray), "local gray preview " + gray);
        }
        for (String other : new String[]{"屏幕上下灰色的雨", "不要让屏幕变成灰色", "飘落灰色花瓣", "统计灰色像素", "让屏幕下雨"}) {
            check(!ScreenColors.matches(other), "gray false positive " + other);
        }
        String command = "我想让屏幕点击位置出现碎裂特效";
        check(EffectDesigns.looksVisual(command) && EffectDesigns.match(command, false) == -1
                && EffectDesigns.match(command, true) == 0, "crack routing");
        check(!EffectDesigns.looksVisual("Python 统计点击次数") && EffectDesigns.looksVisual("飘落蓝色花瓣"),
                "mode routing");
        String prompt = EffectDesigns.prompt(command);
        check(prompt.contains(command) && prompt.contains("crack") && !prompt.contains("标准输入"), "effect prompt");
        for (AiProfile.Service service : AiProfile.Service.values()) {
            AiProfile profile = new AiProfile(service, "model", "https://example.org/v1");
            String body = profile.request(prompt, Collections.emptyList(), null, true);
            check(body.contains("动态视觉设计师") && body.contains(command) && !body.contains("image_url"),
                    "effect JSON " + service);
            check(!profile.request(command).contains("动态视觉设计师"), "regular AI isolation");
        }
        String json = """
                {"title":"棱镜脉冲","layers":[
                  {"shape":"polygon","points":[-1,0,0,-1,1,0,0,1],"trigger":"tap","colors":["#4BD9C7"]},
                  {"shape":"bolt","count":4,"delay":0.08,"life":1.5,"trigger":"both"},
                  {"shape":"heart","trigger":"auto","origin":"bottom","interval":0.4,"spin":75}
                ]}
                """;
        Entry custom = EffectDesigns.parse("```json\n" + json + "```").tune(1.5f, .8f, -.5f);
        check(custom.visual() && custom.program.layers.length == 3 && custom.script.isEmpty(), "parse design");
        check(custom.program.layers[2].interval == .4f, "preserve valid model interval");
        String brokenIntervals = """
                {"layers":[
                  {"shape":"dot","trigger":"tap","interval":1000},
                  {"shape":"ring","trigger":"auto","interval":0},
                  {"shape":"dot","trigger":"auto","interval":0.01},
                  {"shape":"star","trigger":"auto","interval":100},
                  {"shape":"spark","trigger":"auto","interval":-1}
                ]}
                """;
        Entry repaired = EffectDesigns.parse(brokenIntervals);
        EffectProgram.Layer[] fixed = EffectProgram.parse(repaired.program.source).layers;
        check(fixed[0].interval == .45f && fixed[1].interval == .45f && fixed[2].interval == .05f
                && fixed[3].interval == 10f && fixed[4].interval == .45f, "safe model intervals persist");
        check(EffectChanges.parse(custom, brokenIntervals).program.source.equals(repaired.program.source),
                "same interval policy when revising");
        try {
            EffectProgram.parse(brokenIntervals);
            throw new AssertionError("invalid import accepted");
        } catch (IOException expected) {
            check(expected.getMessage().contains("0.05 到 10 秒"), "explain manual import limits");
        }
        check(EffectChanges.prompt(custom, "改成桃粉色", true).contains(custom.program.source), "revision context");
        Entry variant = EffectChanges.parse(custom, json.replace("#4BD9C7", "#FFC8D4"));
        check(!TaskSession.same(variant, custom) && variant.program.source.contains("#FFC8D4")
                && custom.program.source.contains("#4BD9C7") && variant.speed == 1.5f, "revision is independent");
        check(EffectChanges.parse(TaskBook.sample(2), json).program != null, "recompose built-in");
        Entry slower = EffectChanges.offline(custom, "慢一点");
        check(slower.program != null && slower.speed < custom.speed, "offline control");
        for (String bad : new String[]{"Shell\necho unsafe", "无法执行", "{\"layers\":[]}",
                brokenIntervals.replace("1000", "\"1000\""), brokenIntervals.replace("1000", "0,\"code\":1"),
                brokenIntervals.replace("1000", "0,\"opacity\":2")}) {
            try {
                EffectDesigns.parse(bad);
                throw new AssertionError("Accepted non-effect content");
            } catch (IOException expected) { /* never pass model output to script execution */ }
        }
        JSONObject unsafe = new JSONObject(custom.encode()).put("script", "echo unsafe");
        check(Entry.decode(unsafe.toString()) == null, "script/effect mix");
        check(Entry.decode(new JSONObject(custom.encode()).put("program", "{}").toString()) == null, "invalid stored scene");
        Context isolated = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                return super.getSharedPreferences("effect_flow_check_" + name, mode);
            }
        };
        try {
            for (int i = 0; i < EffectDesigns.NAMES.length; i++) {
                Entry example = EffectDesigns.example(i);
                check(example.title.equals(EffectDesigns.NAMES[i]) && example.hint().contains("层"), "example " + i);
                check(Entry.decode(example.encode()).visual(), "example round-trip");
            }
            TaskBook.save(isolated, true, custom);
            TaskBook.save(isolated, true, variant);
            TaskBook.save(isolated, false, custom.stamp("已体验"));
            for (boolean saved : new boolean[]{true, false}) {
                Entry stored = TaskBook.lookup(isolated, saved, custom.id);
                check(stored.program.source.equals(custom.program.source) && stored.intensity == .8f, "saved design");
            }
            EffectPrefs.select(isolated, variant, true);
            Entry selected = EffectPrefs.selected(isolated);
            check(selected.program.source.equals(variant.program.source) && selected.wind == -.5f, "wallpaper round-trip");
            history(isolated, custom);
        } finally {
            isolated.getSharedPreferences("terminal_tasks_v1", Context.MODE_PRIVATE).edit().clear().commit();
            EffectPrefs.store(isolated).edit().clear().commit();
        }
    }

    private static void history(Context isolated, Entry custom) throws Exception {
        SharedPreferences prefs = isolated.getSharedPreferences("terminal_tasks_v1", Context.MODE_PRIVATE);
        Entry unchanged = TaskBook.lookup(isolated, false, custom.id);
        TaskBook.items(isolated, false).clear();
        Entry script = TaskBook.draft("引号 \"", TaskBook.SHELL, "echo \"a\\b\"\necho 好");
        check(TaskBook.save(isolated, false, script), "store script");
        check(TaskBook.lookup(isolated, false, custom.id) == unchanged, "reuse validated history rows");
        String raw = prefs.getString("recent", "");
        check(Entry.decode(new org.json.JSONArray(raw).getString(0)).script.equals(script.script), "escaped history");
        check(!TaskBook.save(isolated, false, custom.tune(20, 1, 0))
                && TaskBook.lookup(isolated, false, custom.id).speed == custom.speed, "invalid update rejected");
        prefs.edit().putString("recent", "invalid").apply();
        check(TaskBook.items(isolated, false).isEmpty(), "external change invalidates snapshot");
        prefs.edit().putInt("recent", 1).apply();
        check(TaskBook.items(isolated, false).isEmpty(), "incorrect preference type");
        String legacy = EffectDesigns.example(0).program.source.replace("\"trigger\":\"follow\"", "\"trigger\":\"tap\"");
        Entry old = TaskBook.design(EffectProgram.parse(legacy));
        org.json.JSONArray rows = new org.json.JSONArray().put("broken").put(old.encode());
        for (int n = 0; n < TaskBook.LIMIT; n++) rows.put(script.variant().encode());
        prefs.edit().putString("saved", rows.toString()).apply();
        check(TaskBook.items(isolated, true).size() == TaskBook.LIMIT
                && !TaskBook.save(isolated, true, custom), "limit applies to valid favorites");
        check(TaskBook.lookup(isolated, true, old.id).program.layers[0].trigger.equals("follow"), "legacy upgrade");
        check(TaskBook.save(isolated, true, old.rename("旧收藏"))
                && TaskBook.lookup(isolated, true, old.id).program.layers[0].trigger.equals("follow"),
                "migration also applied to replacement");
        TaskBook.remove(isolated, true, old.id);
        check(TaskBook.lookup(isolated, true, old.id) == null, "remove invalidates snapshot");
    }

    static void grayPreview(Instrumentation test) {
        Intent intent = new Intent(test.getTargetContext(), TerminalActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        TerminalActivity terminal = (TerminalActivity) test.startActivitySync(intent);
        try {
            test.runOnMainSync(() -> {
                EditText request = terminal.findViewById(R.id.terminal_request);
                request.setText("保留草稿");
                check(terminal.page.getFocusables(View.FOCUS_FORWARD).stream()
                        .filter(v -> v instanceof EditText).count() == 1, "single composer");
                check((hasText(terminal.page, "任务管理") || hasText(terminal.page, "生成记录"))
                        && !hasText(terminal.page, "全局滤镜")
                        && !hasText(terminal.page, "写代码"), "task management instead of tools");
                check(hasText(terminal.page,"灵感广场"), "examples at composer");
                tap(terminal, "灵感广场");
            });
            test.waitForIdleSync();
            test.runOnMainSync(() -> {
                for (String name : new String[]{"特效", "工具", "游戏", "自动化", "精选"}) tapPanel(terminal, name);
                terminal.panelSheet.dismiss();
                EditText request = terminal.findViewById(R.id.terminal_request);
                check("保留草稿".contentEquals(request.getText()), "draft across sections");
                for (String command : new String[]{"用摄像头做手势游戏", "做一个桌面时钟", "每隔半小时提醒我喝水",
                        "给屏幕加个暖色滤镜", "让桌面图标排成圆环", "做个帮我决定晚餐吃什么的转盘"}) {
                    request.setText(command);
                    check(hasText(terminal.page, "生成") && hasText(terminal.page, "AI 自动选择"), command);
                }
            });
            shortcut(test, terminal, "全局滤镜", FilterCenterActivity.class);
            shortcut(test, terminal, "编辑 HTML 源码", CodeStudioActivity.class);
            shortcut(test, terminal, "小应用编辑器", MiniStudioActivity.class);
            shortcut(test, terminal, "传感器", SensorCenterActivity.class);
            checkDestination(test, terminal, "让屏幕下雨", "预览", TaskDetailActivity.class);
            checkDestination(test, terminal, "重力弹珠", "预览", CodeStudioActivity.class);
            checkDestination(test, terminal, MiniDesign.EXAMPLES[0], "预览", MiniStudioActivity.class);
            checkDestination(test, terminal, "打开滤镜中心", "打开", FilterCenterActivity.class);
            checkDestination(test, terminal, FilterDesign.presets().get(0).encode(), "预览", FilterCenterActivity.class);
            checkDestination(test, terminal, "打开传感器中心", "打开", SensorCenterActivity.class);
            checkDestination(test, terminal, "本机 ADB", "打开", DeviceBridgeActivity.class);
            rapidEdit(test, terminal);
            test.runOnMainSync(() -> {
                for (View view : terminal.page.getFocusables(View.FOCUS_FORWARD)) {
                    if (view instanceof EditText request) request.setText("我想让屏幕变成灰色");
                }
                tap(terminal, "生成");
                check(terminal.scroll.getLayerType() == View.LAYER_TYPE_HARDWARE, "local preview");
                tap(terminal, "看原色");
                check(terminal.scroll.getLayerType() == View.LAYER_TYPE_NONE, "preview restored");
                tap(terminal, "预览灰度");
                tap(terminal, "关闭");
                check(terminal.scroll.getLayerType() == View.LAYER_TYPE_NONE, "preview closed");
                tap(terminal, "生成");
                tap(terminal, terminal.compactLabels() ? "作品" : "我的作品");
                check(terminal.scroll.getLayerType() == View.LAYER_TYPE_NONE, "history keeps original colors");
            });
            test.waitForIdleSync();
            test.runOnMainSync(() -> {
                check(!terminal.page.isShown() && hasText(terminal.scroll,"最近任务"), "inline shelf");
                tap(terminal, "最近任务");
                tap(terminal, "收藏");
                tap(terminal, "全部");
                boolean searched = false;
                for (View v : terminal.scroll.getFocusables(View.FOCUS_FORWARD)) if (v instanceof EditText query && query.isShown()) {
                    check(query.getId()!=R.id.terminal_request, "hidden composer in shelf");
                    query.setText("unmatched-e2e-search-term");
                    tap(terminal, "清除");
                    check(query.length() == 0, "clear work search");
                    query.setText("窗口");
                    searched = true;
                }
                check(searched,"one visible search field");
                tap(terminal, terminal.compactLabels() ? "桌面" : "我的桌面");
                check(hasText(terminal.scroll,"组合预览") && hasText(terminal.scroll,"叠加功能"), "inline desktop");
                tap(terminal, terminal.compactLabels() ? "作品" : "我的作品");
                check(hasText(terminal.scroll,"窗口"), "query preserved across sections");
                tap(terminal, "任务");
                EditText request = terminal.findViewById(R.id.terminal_request);
                check(request.isShown() && "我想让屏幕变成灰色".contentEquals(request.getText()), "draft survives navigation");
                tap(terminal, "工具");
            });
            test.waitForIdleSync();
            test.runOnMainSync(() -> {
                check(hasText(terminal.panelSheet.body,"设备联动") && !hasText(terminal.panelSheet.body,"我的桌面")
                        && !hasText(terminal.panelSheet.body,"灵感广场"), "tools have no duplicate entrances");
                terminal.panelSheet.dismiss();
            });
            test.waitForIdleSync();
        } finally {
            test.runOnMainSync(terminal::finish);
            test.waitForIdleSync();
        }
        directDesktopExample(test);
    }

    private static void directDesktopExample(Instrumentation test) {
        Instrumentation.ActivityMonitor preview = test.addMonitor(DesktopPreviewActivity.class.getName(),
                new Instrumentation.ActivityResult(android.app.Activity.RESULT_CANCELED, null), true);
        CodeStudioActivity studio = null;
        try {
            studio = (CodeStudioActivity) test.startActivitySync(
                    new Intent(test.getTargetContext(), CodeStudioActivity.class)
                            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK).putExtra("review", true)
                            .putExtra("example", DesktopTask.PULSE));
            long deadline = android.os.SystemClock.uptimeMillis() + 5000;
            while (preview.getHits() == 0 && android.os.SystemClock.uptimeMillis() < deadline)
                android.os.SystemClock.sleep(25);
            test.waitForIdleSync();
            check(preview.getHits() == 1, "direct desktop example previews once after loading");
        } finally {
            if (studio != null) test.runOnMainSync(studio::finish);
            test.removeMonitor(preview);
            test.waitForIdleSync();
        }
    }

    private static boolean hasText(View root, String title) {
        ArrayList<View> matches = new ArrayList<>();
        root.findViewsWithText(matches, title, View.FIND_VIEWS_WITH_TEXT);
        return matches.stream().anyMatch(v -> v.isShown() && v instanceof android.widget.TextView label
                && title.contentEquals(label.getText()));
    }

    private static void tapPanel(TerminalActivity screen, String title) {
        ArrayList<View> matches = new ArrayList<>();
        screen.panelSheet.body.findViewsWithText(matches, title, View.FIND_VIEWS_WITH_TEXT);
        for (View v : matches) {
            if (!(v instanceof android.widget.TextView label) || !title.contentEquals(label.getText())) continue;
            while (!v.isClickable() && v.getParent() instanceof View parent) v = parent;
            if (v.isShown() && v.performClick()) return;
        }
        throw new AssertionError("Panel item not found " + title);
    }

    private static void shortcut(Instrumentation test, TerminalActivity screen, String title, Class<?> destination) {
        Instrumentation.ActivityMonitor route = test.addMonitor(destination.getName(), null, true);
        try {
            test.runOnMainSync(() -> tap(screen, "工具"));
            test.waitForIdleSync();
            test.runOnMainSync(() -> tapPanel(screen, title));
            check(route.getHits() == 1, "shortcut " + title);
        } finally { test.removeMonitor(route); }
    }

    private static void rapidEdit(Instrumentation test, TerminalActivity terminal) {
        Instrumentation.ActivityMonitor route = test.addMonitor(CodeStudioActivity.class.getName(), null, true);
        try {
            test.runOnMainSync(() -> {
                EditText field = terminal.findViewById(R.id.terminal_request);
                field.setText("让屏幕下雨");
                field.getText().replace(0, field.length(), "节拍");
                field.getText().append("弹跳");
                tap(terminal, "预览"); // Tap before the deferred label update runs.
            });
            check(route.getHits() == 1, "immediate submit must use the most recent edit");
        } finally { test.removeMonitor(route); }
    }

    private static void checkDestination(Instrumentation test, TerminalActivity terminal, String request,
                                         String action, Class<?> destination) {
        Instrumentation.ActivityMonitor route = test.addMonitor(destination.getName(), null, true);
        try {
            test.runOnMainSync(() -> {
                for (View view : terminal.page.getFocusables(View.FOCUS_FORWARD)) {
                    if (view instanceof EditText field) field.setText(request);
                }
                tap(terminal, action);
            });
            check(route.getHits() == 1, "wrong destination " + destination.getSimpleName());
        } finally { test.removeMonitor(route); }
    }

    private static void tap(Page terminal, String label) {
        ArrayList<View> matches = new ArrayList<>();
        terminal.getWindow().getDecorView().findViewsWithText(matches, label, View.FIND_VIEWS_WITH_TEXT);
        for (View view : matches) {
            if (view instanceof android.widget.Button button && label.contentEquals(button.getText())
                    && button.isShown() && button.performClick()) return;
        }
        throw new AssertionError("Button not found " + label);
    }

    private static void check(boolean ok, String message) {
        if (!ok) throw new AssertionError(message);
    }
}
