package ime.eevee;

import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.util.Collections;

import ime.eevee.AiProfile.Purpose;
import ime.eevee.TaskBook.Entry;

/** Offline protocol, revision and persistence checks. No worker or provider is started here. */
final class CreativeChecks {
    private static final String DRAW = "let n = 0;\nfunction draw(f){ f.ctx.fillRect(f.x,f.y,++n,2) }";
    private static final String GL = "function draw(f){ f.gl.clear(f.gl.COLOR_BUFFER_BIT) }";

    static void run(Context target) throws Exception {
        check(CreativeExample.match("掌心水族箱") == CreativeExample.LAGOON
                && CreativeExample.match("画轨运球") == CreativeExample.RAIL
                && CreativeExample.match("画轨运球，加上跳跃") == null, "only route exact examples");
        check(EffectDesigns.looksVisual("做一个有机关的重力闯关游戏")
                && EffectDesigns.looksVisual("让鱼缸里的鱼跟着食物游")
                && !EffectDesigns.looksVisual("写脚本统计游戏时长"), "interactive auto mode");
        check(CreativeProgram.prompt("变个玩法").contains("f.stroke")
                && CreativeProgram.api().contains("f.tiltAvailable"), "interaction API");
        for (int rotation = 0; rotation < 4; rotation++) {
            float[] expected = {-3f, 4f, 3f, -4f};
            check(TiltInput.horizontal(rotation, 3, 4) == expected[rotation]
                    && TiltInput.horizontal(rotation, -4, 3) == expected[(rotation + 1) % 4],
                    "screen gravity rotation " + rotation);
        }
        for (CreativeExample sample : CreativeExample.values()) {
            Entry item = sample.open(target);
            Entry saved = Entry.decode(item.encode());
            if (sample == CreativeExample.RAIL) {
                check(!item.creative.usesWind() && !item.creative.usesIntensity(), "hide unused controls");
            }
            check(saved != null && saved.creative.source.equals(item.creative.source)
                    && saved.id.equals(item.id) && saved.hint().equals(sample.hint)
                    && saved.creative.usesTilt() == (sample == CreativeExample.LAGOON || sample == CreativeExample.SAIL),
                    "bundled scene " + sample.title);
        }
        String scene = "// EEVEE 2d 指尖流光\n" + DRAW;
        CreativeProgram art = CreativeProgram.parse("\u0060\u0060\u0060js\r\n" + scene + "\r\n\u0060\u0060\u0060");
        check(art.title.equals("指尖流光") && art.engine.equals("2d") && art.source.equals(DRAW)
                && art.format().equals(scene), "fenced code and metadata");
        check(CreativeProgram.parse(GL).engine.equals("webgl"), "detect WebGL");
        CreativeProgram second=CreativeProgram.parse("// EEVEE webgl2 星海\n"+GL);
        check("webgl2".equals(second.engine) && CreativeProgram.parse(second.format()).engine.equals("webgl2"),
              "WebGL 2 survives project round trip");
        check(CreativeProgram.parse(DRAW).engine.equals("2d"), "detect canvas");
        check(CreativeProgram.looksLikeCode(scene) && CreativeProgram.looksLikeCode(GL)
                && !CreativeProgram.looksLikeCode("星河花雨")
                && !CreativeProgram.looksLikeCode("{\"layers\":[]}"), "import routing");
        String json = new JSONObject().put("engine", "webgl").put("title", "星空").put("source", GL).toString();
        check(CreativeProgram.looksLikeCode(json) && CreativeProgram.parse(json).source.equals(GL), "import JSON");
        for (String invalid : new String[]{"", "Python\nprint(3)", "Shell\necho hi", "// EEVEE sh test\n" + DRAW,
                "function render(){}", "<script>" + DRAW + "</script>", "{\"source\":[]}", "{\"layers\":[]}",
                new JSONObject(json).put("script", "echo hi").toString(), DRAW + "/*\u0000*/",
                DRAW + new String(new char[CreativeProgram.MAX_SOURCE]).replace('\u0000', ' ') + "x"}) {
            try {
                CreativeProgram.parse(invalid);
                throw new AssertionError("Invalid effect accepted");
            } catch (IOException expected) { /* Reject, never run as a terminal script. */ }
        }

        String large = DRAW + "/*" + new String(new char[160_000]).replace('\u0000', 'x') + "*/";
        Entry largeTask = TaskBook.creative(CreativeProgram.of("大场景", "2d", large));
        check(large.equals(Entry.decode(largeTask.encode()).creative.source), "expanded source round trip");
        Entry original = TaskBook.creative(art).tune(1.4f, 1.5f, -.2f);
        check(original.visual() && !original.nativeVisual() && original.script.isEmpty() && original.program == null
                && original.hint().contains("Canvas"), "runtime isolation");
        Entry copy = Entry.decode(original.encode());
        check(copy != null && copy.creative.format().equals(scene) && copy.id.equals(original.id), "task codec");
        check(Entry.decode(new JSONObject(copy.encode()).put("script", "echo hi").toString()) == null
                && Entry.decode(new JSONObject(copy.encode()).put("kind", TaskBook.SHELL).toString()) == null
                && Entry.decode(new JSONObject(copy.encode()).put("sample", 0).toString()) == null
                && Entry.decode(new JSONObject(copy.encode()).put("program", "{}").toString()) == null
                && Entry.decode(new JSONObject(copy.encode()).put("creative", "oops").toString()) == null,
                "reject mixed tasks");
        Entry revised = EffectChanges.parse(original, "// EEVEE webgl 星际流光\n" + GL);
        String followUp = EffectChanges.prompt(revised, "改为青色", true);
        check(!revised.id.equals(original.id) && revised.speed == original.speed
                && revised.intensity == original.intensity && revised.wind == original.wind
                && followUp.contains(GL) && followUp.contains("改为青色") && !followUp.contains(DRAW)
                && EffectChanges.prompt(revised, "解释", false).contains(GL), "revise the latest source");
        Entry slower = EffectChanges.offline(original, "慢一点");
        check(slower.creative == art && slower.speed < original.speed && !slower.id.equals(original.id), "offline tuning");

        for (AiProfile.Service service : AiProfile.Service.values()) {
            AiProfile profile = new AiProfile(service, "preview", "https://example.org/v1");
            String body = profile.request(followUp, Collections.emptyList(), null, Purpose.CREATIVE);
            check(body.contains("JavaScript") && body.contains("draw(f)") && body.contains("改为青色")
                    && !body.contains("不生成程序代码") && !body.contains("image_url"), "creative prompt " + service);
            try {
                profile.request(followUp, Collections.emptyList(), "unrelated", Purpose.CREATIVE);
                throw new AssertionError("Accepted an attachment");
            } catch (JSONException expected) { /* A drawing request cannot include screenshots. */ }
        }

        Context isolated = new ContextWrapper(target) {
            @Override public SharedPreferences getSharedPreferences(String name, int mode) {
                return super.getSharedPreferences("creative_check_" + name, mode);
            }
        };
        SharedPreferences store = isolated.getSharedPreferences("terminal_tasks_v1", Context.MODE_PRIVATE);
        store.edit().clear().commit();
        try {
            TaskBook.save(isolated, false, revised.stamp("已生成"));
            TaskBook.save(isolated, true, original.rename("收藏的流光"));
            Entry saved = TaskBook.lookup(isolated, true, original.id);
            Entry recent = TaskBook.lookup(isolated, false, revised.id);
            check(saved.title.equals("收藏的流光") && saved.creative.source.equals(DRAW)
                    && recent.creative.source.equals(GL) && recent.speed == original.speed, "history and favorites");
        } finally {
            store.edit().clear().commit();
        }
    }

    private static void check(boolean ok, String what) {
        if (!ok) throw new AssertionError(what);
    }
}
