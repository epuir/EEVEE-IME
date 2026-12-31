package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;

import java.io.IOException;
import java.util.Collections;

final class MiniChecks {
    private static void check(boolean ok, String label) {
        if (!ok) throw new AssertionError("Mini apps: " + label);
    }

    static void run(Context app) {
        try {
            check(MiniSpec.matches("帮我做一个可以悬浮的小鱼缸") && MiniSpec.matches("桌面小组件")
                    && MiniSpec.matches("制作一个桌面时钟") && MiniSpec.matches("做个计算器") && !MiniSpec.matches("打开计算器")
                    && MiniSpec.matches("每隔半小时提醒我喝水") && !MiniSpec.matches("让屏幕下雨"), "routing");
            for (String example : MiniDesign.EXAMPLES) {
                MiniSpec spec = MiniSpec.parse(example);
                check(MiniSpec.parse(spec.source).source.equals(spec.source), "round trip");
                for (boolean compact : new boolean[]{false,true}) {
                    MiniState state = new MiniState(app, spec, null);
                    MiniPanel panel = new MiniPanel(app, spec, state, compact, null);
                    panel.measure(View.MeasureSpec.makeMeasureSpec(680, View.MeasureSpec.EXACTLY),
                            View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED));
                    panel.layout(0, 0, 680, panel.getMeasuredHeight());
                    Bitmap picture = Bitmap.createBitmap(680, 500, Bitmap.Config.ARGB_8888);
                    panel.draw(new Canvas(picture));
                    picture.recycle();
                    interact(panel);
                    panel.refresh();
                }
            }
            String block = "{\"type\":\"text\",\"text\":\"" + String.join("", Collections.nCopies(210, "字")) + "\"}";
            String many = String.join(",", Collections.nCopies(MiniSpec.MAX_BLOCKS, block));
            String full = "{\"title\":\"长面板\",\"blocks\":[" + many + "]}";
            MiniSpec expanded = MiniSpec.parse(full);
            check(expanded.source.length() > 12000 && expanded.blocks.size() == MiniSpec.MAX_BLOCKS
                    && MiniSpec.parse(expanded.source).blocks.size() == MiniSpec.MAX_BLOCKS, "expanded component budget");
            try {
                MiniSpec.parse(full.substring(0, full.length() - 2) + "," + block + "]}");
                throw new AssertionError("accepted too many components");
            } catch (IOException expected) { /* bounded */ }
            MiniSpec water = MiniSpec.parse(MiniDesign.EXAMPLES[1]);
            MiniState drinks = new MiniState(app, water, null);
            drinks.act(water.blocks.get(2));
            check("1 / 8 杯".equals(drinks.display(water.blocks.get(0))), "state binding");
            MiniState restart = new MiniState(app, water, drinks.encode());
            check(restart.number("cups") == 1, "persistent state");
            restart.act(water.blocks.get(3));
            check(restart.number("cups") == 0, "reset state");
            MiniSpec bill = MiniSpec.parse(MiniDesign.EXAMPLES[2]);
            MiniState input = new MiniState(app, bill, null);
            input.set("bill","17");
            input.act(bill.blocks.get(2));
            check("8.5".equals(input.get("share")), "math");
            check("7".equals(MiniMath.calculate("2*({bill}-3)/4", input)), "precedence");
            input.set("bill","100+50");
            check(MiniMath.calculate("{bill}", input).contains("检查"), "input is not syntax");
            input.set("bill","PRIVATE_SAMPLE");
            MiniSpec timer = MiniSpec.parse(MiniDesign.EXAMPLES[4]);
            MiniState clock = new MiniState(app, timer, null);
            MiniSpec.Block countdown = timer.blocks.get(0);
            clock.act(countdown);
            check(clock.running("focus") && clock.remaining(countdown) > 1490000, "start timer");
            clock.act(countdown);
            check(!clock.running("focus") && clock.remaining(countdown) > 1490000, "pause timer");
            clock.resetTimer("focus");
            check(clock.display(countdown).equals("25:00"), "reset timer");
            for (String invalid : new String[]{
                    "{\"title\":\"X\",\"blocks\":[],\"script\":\"run\"}",
                    "{\"title\":\"X\",\"blocks\":[{\"type\":\"button\",\"label\":\"x\",\"action\":\"shell\"}]}",
                    "{\"title\":\"X\",\"blocks\":[{\"type\":\"clock\"}],\"rule\":{\"trigger\":\"interval\",\"value\":1,\"message\":\"x\"}}",
                    "{\"title\":\"X\",\"blocks\":[{\"type\":\"clock\",\"type\":\"art\"}]}",
                    "{\"title\":\"X\",\"blocks\":[{\"type\":\"button\",\"action\":\"calc\",\"text\":\"console()\",\"label\":\"x\"}]}",
                    "{\"title\":\"X\",\"blocks\":[[[[[[[[]]]]]]]]}",
                    "{\"title\":\"X\",\"kind\":\"automation\",\"blocks\":[{\"type\":\"clock\"}]}",
                    "{\"title\":\"X\",\"blocks\":[{\"type\":\"input\",\"key\":\"@secret\"}]}"}) {
                try { MiniSpec.parse(invalid); throw new AssertionError("accepted invalid recipe"); }
                catch (IOException expected) { /* expected */ }
            }
            String prompt = MiniDesign.protocol("改成蓝色","app",bill,false,false);
            check(!prompt.contains("PRIVATE_SAMPLE") && prompt.contains("聚餐平摊") && !prompt.contains("shake"), "model privacy");
            for (AiProfile.Service service : AiProfile.Service.values()) {
                AiProfile profile = new AiProfile(service, "test","https://example.org");
                String body = profile.request(prompt, Collections.emptyList(), null, AiProfile.Purpose.MINI);
                check(body.contains("小应用设计师") && !body.contains("image_url"), "model request");
            }
            check(MiniDesign.checked(MiniDesign.EXAMPLES[5], "automation", false).rule.value == 1800, "automation");
            check(MiniSpec.parse(MiniDesign.EXAMPLES[5]).describeRule().contains("「累计提醒」 增加 1"), "rule label");
            try { MiniDesign.checked(MiniDesign.EXAMPLES[3], "automation", false); throw new AssertionError("unsupported shake"); }
            catch (IOException expected) { /* expected */ }
        } catch (Exception e) { throw new AssertionError(e); }
    }

    private static void interact(View v) {
        if (v instanceof EditText field) field.setText("17");
        else if (v instanceof Button) v.performClick();
        if (v instanceof ViewGroup group)
            for (int i=0; i<group.getChildCount(); i++) interact(group.getChildAt(i));
    }
}
