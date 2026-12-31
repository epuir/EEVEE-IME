package ime.eevee;

import android.content.Context;
import org.json.JSONObject;
import java.io.IOException;
import java.util.Collections;

final class CodeBookChecks {
    static void run(Context c) throws Exception {
        check(SynthBus.uses(CodeBook.example(c, "synth")) && SynthBus.uses(CodeBook.example(c, "dance"))
                && !SynthBus.uses(CodeBook.example(c, "sidebar"))
                && CodeBook.prompt(c, "做声音合成器", "").contains("ee.sound.play")
                && CodeBook.prompt(c, "桌面图标点击音效", "").contains("ee.sound.play"), "audio routes");
        check(DesktopTask.uses(CodeBook.example(c, "dance"))
                && CodeBook.prompt(c, "让桌面图标跟着音乐跳舞", "").contains("ee.onDesktop")
                && !DesktopTask.requested("让侧边栏图标跟音乐跳舞"), "desktop route");
        String desktop = CodeBook.prompt(c, "做个3D星球桌面", "");
        check(desktop.contains("f.pixelRatio") && desktop.contains("无需画布")
                && !desktop.contains("endFreq") && CodeBook.prompt(c, "桌面图标点击音效", "").contains("endFreq"),
                "desktop render budget and optional sound controls");
        String add = "给桌面加一个下雨效果", replace = "重新设计整个伊布桌面，做成深海";
        String layer = CodeBook.example(c, "pulse");
        String marked = DesktopTask.generated(c, replace, "", layer);
        check(CodeBook.prompt(c,add,"").contains("eevee-layer") && CodeBook.prompt(c,replace,"").contains("eevee-base")
                && !DesktopTask.redesign("重新设计桌面图标的点击效果") && !DesktopTask.redesign("不要替换桌面，只加个时钟")
                && DesktopTask.baseSource(marked) && DesktopTask.defaultLayer(c,DesktopTask.generated(c,add,"",marked))
                && !DesktopTask.defaultLayer(c,CodeBook.example(c,"orbit")), "desktop role selection");
        try {
            DesktopTask.generated(c, add, "", "<html><meta name=\"eevee-desktop\"></html>");
            throw new AssertionError("missing frame handler accepted");
        } catch (IOException expected) { /* Missing handlers must fail before application. */ }
        check(DesktopTask.uses(CodeBook.example(c, "compass"))
                && CodeBook.prompt(c, "长按桌面显示自定义菜单", "").contains("controls.overlay")
                && desktop.contains("doubleTap") && desktop.contains("多指") && desktop.contains("pageOffset"),
                "programmable launcher commands");
        check(DesktopTask.requested("伊布桌面，给图标加一个悬浮徽标") &&
                desktop.contains("ee.physics()") && desktop.contains("ee.onDesktop")
                && desktop.contains("f.touches") && desktop.contains("f.art") && desktop.contains("WebGL")
                && desktop.contains("ee.sound") && desktop.contains("f.sensors"), "scene generation");
        check(DesktopSensors.selected(c,null,true) == 0 &&
                DesktopSensors.summary(-1).equals("9 项已开启"), "desktop sensor allowlist");
        for (String key : new String[]{"orbit","float"}) {
            String example = CodeBook.example(c,key);
            check(DesktopTask.uses(example) && SynthBus.uses(example)
                    && CodeBook.prompt(c,"加上发光效果",example).contains("f.touches"), "desktop revision "+key);
        }
        check(CodeBook.matches("请做一个前置摄像头实现的像素相机") && CodeBook.matches("自由编程") &&
                !CodeBook.matches("打开相机") && !CodeBook.matches("窗沿接雨") &&
                !CodeBook.matches("创建一个桌面组件") && CodeBook.html("<!DOCTYPE html>"), "routing");
        String program = "<!doctype html><html><title>试算</title><script>ee.set('n', 7)</script></html>";
        check(CodeBook.parse("```html\n" + program + "\n```", true).equals(program), "fences");
        for (String broken : new String[]{"<html>truncated", "解释", "<html>\0</html>"}) {
            try { CodeBook.parse(broken, true); throw new AssertionError("incomplete document accepted"); }
            catch (IOException expected) { /* preserve old source */ }
        }
        for (String name : CodeBook.EXAMPLES) {
            String source = CodeBook.example(c, name);
            check(!CodeBook.title(source).equals("我的程序") && source.contains("<script")
                    && !source.contains("https://"), "offline " + name);
        }
        String id = CodeBook.create(c, program);
        try {
            deviceChoices(c, id, program);
            CodeBook.save(c, id, "{\"tag\":\"PRIVATE_TEST_TAG\"}");
            check(CodeBook.data(c,id).contains("PRIVATE_TEST_TAG"), "storage");
            CodeBook.save(c, id, new String(new char[CodeBook.STATE_BYTES+1]));
            check(CodeBook.data(c,id).contains("PRIVATE_TEST_TAG"), "quota");
            String prompt = CodeBook.prompt(c, "换主题", CodeBook.load(c,id));
            check(prompt.contains("试算") && !prompt.contains("PRIVATE_TEST_TAG") && prompt.contains("ee.onCamera"), "privacy");
            for (AiProfile.Service service : AiProfile.Service.values()) {
                AiProfile profile = new AiProfile(service,"test","https://example.org");
                String body = profile.request(prompt, Collections.emptyList(), null, AiProfile.Purpose.CODE);
                check(body.contains("内联 CSS") && !body.contains("image_url") && !body.contains("PRIVATE_TEST_TAG"), "request");
                JSONObject request = new JSONObject(body);
                if (service == AiProfile.Service.AIOA) {
                    check(request.getString("model").equals("test") && request.getBoolean("stream")
                            && request.getJSONArray("connectors").length() == 0 && request.length() == 4
                            && request.getString("input").endsWith("本轮输入（按上述规则处理）\n" + prompt),
                            "AIOA HTML request");
                }
                String content = JSONObject.quote(program);
                String reply = service == AiProfile.Service.OPENAI || service == AiProfile.Service.AIOA
                        ? "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":" + content + "}]}]}"
                        : "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":" + content + "}}]}";
                check(program.equals(CodeBook.parse(profile.parse(reply, AiProfile.Purpose.CODE),true)), "provider HTML");
            }
        } finally { CodeBook.delete(c, id); }
        CodeBook.save(c,id,"{\"test\":1}");
        check(CodeBook.load(c,id)==null && CodeBook.data(c,id).equals("{}"), "stale callback");
        SensorFrame f = new SensorFrame();
        f.sample(Signal.TILT, .1f, -.4f);
        check(new JSONObject(f.json()).getBoolean("tiltAvailable"), "sensor");
        f.clear();
        JSONObject empty = new JSONObject(f.json());
        check(!empty.getBoolean("tiltAvailable") && !empty.has("tiltY"), "empty after stop");
    }
    private static void deviceChoices(Context c, String id, String source) throws Exception {
        CodeDeviceMemory memory = new CodeDeviceMemory(c, id, source, null);
        check(memory.persistent() && memory.read() == null, "no device access by default");
        CodeDeviceMemory.Choice choice = new CodeDeviceMemory.Choice(
                java.util.EnumSet.of(Signal.BATTERY, Signal.TILT), 2, "not-a-camera", true, true);
        memory.remember(choice);
        check(choice.equals(new CodeDeviceMemory(c,id,source,null).read()), "remember lens, options and sensors");
        CodeDeviceMemory.Choice available = choice.available(c);
        check(available.lens()==0 && !available.vision() && !available.audio()
                && available.signals().contains(Signal.BATTERY), "missing lens leaves independent sensors");
        check(!CodeBook.data(c,id).contains("not-a-camera"), "grant hidden from script state");
        check(new CodeDeviceMemory(c,id,source+" ",null).read()==null, "changed source does not inherit");
        String copy=CodeBook.create(c,source);
        try {
            check(new CodeDeviceMemory(c,copy,source,null).read()==null,"copy does not inherit");
        } finally {CodeBook.delete(c,copy);}
        memory.remember(null);
        check(new CodeDeviceMemory(c,id,source,null).read()==null,"explicit stop clears choice");
        CodeDeviceMemory draft=new CodeDeviceMemory(c,null,source,"native-camera");
        draft.remember(choice);
        check(!draft.persistent() && choice.equals(draft.read())
                && new CodeDeviceMemory(c,null,source,"native-camera").read()==null,"draft stays local");
        CodeDeviceMemory sample=new CodeDeviceMemory(c,null,CodeBook.example(c,"native-camera"),"native-camera");
        check(sample.persistent(), "verified example has its own scope");
    }

    private static void check(boolean ok, String name) {
        if (!ok) throw new AssertionError("code: " + name);
    }
}
