package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.view.View;
import android.view.ViewGroup;
import android.widget.TextView;
import java.util.Collections;
import org.json.JSONObject;
import org.json.JSONArray;

final class FilterFlowChecks {
    private static void check(boolean result, String message) {
        if (!result) throw new AssertionError(message);
    }

    static void run() throws Exception {
        FilterDesign day = FilterDesign.presets().get(1), night = FilterDesign.presets().get(0);
        FilterPlan plan = new FilterPlan(day, night, 1320, 420, 3);
        check(plan.at(0) == night && plan.at(419) == night && plan.at(420) == day
                && plan.at(1319) == day && plan.at(1320) == night, "overnight switch");
        FilterPlan daytime = new FilterPlan(day, night, 60, 90, 0);
        check(daytime.at(59) == day && daytime.at(60) == night && daytime.at(90) == day, "day switch");
        check(new FilterPlan(day, null, 60, 90, 0).at(70) == day, "disabled schedule");
        check(FilterPlan.decode(plan.encode()).encode().equals(plan.encode()), "stored plan");
        TaskBook.Entry scene = TaskBook.creative(CreativeProgram.parse(
                "function draw(f){ f.battery; f.level; f.cameraLight; f.steps; f.speedMps; }"));
        OverlayCheckpoint both = OverlayCheckpoint.decode(new OverlayCheckpoint(scene, plan, true, false, -1).encode());
        check(both != null && both.effect.id.equals(scene.id) && both.plan.encode().equals(plan.encode())
                && both.mask == (1 << Signal.BATTERY.ordinal()) && both.effectPaused && !both.filterPaused,
                "combined recovery with independent pause and private sensor filtering");
        check(OverlayCheckpoint.decode(new OverlayCheckpoint(null, plan, false, true, 0).encode()).filterPaused,
                "filter-only recovery");
        check(OverlayCheckpoint.decode(new OverlayCheckpoint(TaskBook.sample(0), null, false, false, 0)
                .encode()).effect.sample == 0, "effect-only recovery");
        check(OverlayCheckpoint.decode(new JSONObject(both.encode()).put("effect", TaskBook.sample(4).encode())
                .toString()) == null, "never restore shell");
        check(OverlayCheckpoint.decode(new JSONObject(both.encode()).put("plan", "broken").toString()) == null,
                "reject malformed snapshot");
        check(FilterPlan.decode(new JSONObject(plan.encode()).put("blur", 999).toString()) == null, "excess blur");
        check(FilterPlan.decode(new JSONObject(plan.encode()).put("end", 1320).toString()) == null, "empty interval");
        check(FilterCenterActivity.matches("打开全局滤镜中心") && FilterCenterActivity.matches("给屏幕加暖色滤镜")
                && !FilterCenterActivity.matches("打开下载文件夹") && !FilterCenterActivity.matches("让屏幕下雨"),
                "filter routing");
        for (AiProfile.Service service : AiProfile.Service.values()) {
            AiProfile profile = new AiProfile(service, "test", "https://example.org");
            String prompt = FilterDesign.prompt("增加细雨", day, VisualCapabilitiesChecks.full());
            String request = profile.request(prompt, Collections.emptyList(), null, AiProfile.Purpose.FILTER);
            check(request.contains("滤镜设计师") && request.contains(day.title) && request.contains("增加细雨")
                    && request.contains("saturation") && request.contains("warmth") && !request.contains("只可组合透明图层")
                    && !request.contains("image_url"), "recipe-only request");
            JSONObject answer = new JSONObject();
            if (service == AiProfile.Service.AIOA) {
                answer.put("status", "completed").put("output_text", night.encode());
            } else if (service == AiProfile.Service.OPENAI) {
                answer.put("status", "completed").put("output", new JSONArray().put(new JSONObject()
                        .put("type", "message").put("content", new JSONArray().put(new JSONObject()
                                .put("type", "output_text").put("text", night.encode())))));
            } else {
                answer.put("choices", new JSONArray().put(new JSONObject().put("message",
                        new JSONObject().put("content", night.encode())).put("finish_reason", "stop")));
            }
            String recipe = profile.parse(answer.toString(), AiProfile.Purpose.FILTER);
            check(FilterDesign.parse(recipe).encode().equals(night.encode()), "recipe response");
        }
    }

    static void ui(Instrumentation test) {
        boolean previous = EffectPrefs.enhanced(test.getTargetContext());
        EffectPrefs.enhanced(test.getTargetContext(), false);
        FilterCenterActivity ui = (FilterCenterActivity) test.startActivitySync(new Intent(
                test.getTargetContext(), FilterCenterActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            test.runOnMainSync(() -> {
                check(find(ui.page, "去终端修改") != null && find(ui.page, "AI 设计") == null && find(ui.page, "ADB 增强调色") == null
                        && find(ui.page, "本机能力") != null && find(ui.page, "显示与亮度") != null
                        && find(ui.page, "快捷开关") != null && find(ui.page, "检测") == null
                        && find(ui.page, "通用 · 免调试").isSelected() && VisualCapabilities.capture(ui).channels == 0
                        && find(ui.page, "试用 10 秒") != null, "draft");
                check(ToneSession.call(ui, ToneProvider.CHECK, null, null).getString("text", "")
                        .contains("通用模式"), "no bridge calls in standard mode");
                if (android.os.Build.VERSION.SDK_INT >= 30) {
                    check(find(ui.page, "ADB 增强").performClick() && EffectPrefs.enhanced(ui)
                            && find(ui.page, "ADB 增强调色") != null && find(ui.page, "检测") != null
                            && find(ui.page, "本机 ADB") != null && !ToneSession.checking()
                            && VisualCapabilities.capture(ui).channels == 0, "enhanced opt-in");
                    check(find(ui.page, "通用 · 免调试").performClick() && !EffectPrefs.enhanced(ui)
                            && find(ui.page, "检测") == null, "return to no debugging");
                }
                for (String label : new String[]{"看原图", "看滤镜", "预设", "调图层", "预设"}) {
                    TextView button = find(ui.page, label);
                    check(button != null && button.performClick(), "toggle " + label);
                }
                check(find(ui.page, "去终端修改") != null && find(ui.page, "AI 设计") == null && !TaskSession.hasOverlay(), "no auto start");
            });
            Instrumentation.ActivityMonitor edit = test.addMonitor(TerminalActivity.class.getName(), null, false);
            try {
                test.runOnMainSync(() -> find(ui.page, "去终端修改").performClick());
                TerminalActivity composer = (TerminalActivity) test.waitForMonitorWithTimeout(edit, 5000);
                check(composer != null, "shared filter editor");
                test.waitForIdleSync();
                test.runOnMainSync(() -> {
                    android.widget.EditText request = composer.findViewById(R.id.terminal_request);
                    check(request.length() == 0 && find(composer.page, "生成") != null
                            && find(composer.page, "修改原作") != null, "isolated filter context");
                    composer.finish();
                });
                test.waitForIdleSync();
                check(!TaskSession.hasOverlay(), "cancel editing leaves filter off");
            } finally { test.removeMonitor(edit); }
        } finally {
            test.runOnMainSync(ui::finish);
            EffectPrefs.enhanced(test.getTargetContext(), previous);
        }
    }

    private static TextView find(View root, String value) {
        if (root instanceof TextView text && value.contentEquals(text.getText())) return text;
        if (root instanceof ViewGroup group) for (int i = 0; i < group.getChildCount(); i++) {
            TextView found = find(group.getChildAt(i), value);
            if (found != null) return found;
        }
        return null;
    }
}
