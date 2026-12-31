package ime.eevee;

import android.app.Instrumentation;
import android.content.Intent;
import android.os.SystemClock;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.concurrent.atomic.AtomicReference;

final class MiniExportChecks {
    private static void check(boolean ok, String label) {
        if (!ok) throw new AssertionError("Mini export: " + label);
    }

    private static final String FORM = """
            {"title":"日常 <测试>","subtitle":"{constructor} / {total}",
             "initial":{"constructor":2,"bill":"6.5"},
             "blocks":[{"type":"input","label":"账单","key":"bill"},
               {"type":"button","label":"加一","key":"constructor","action":"add"},
               {"type":"button","label":"计算","key":"total","action":"calc","text":"({bill}+1)/{constructor}"},
               {"type":"metric","key":"total"},
               {"type":"progress","key":"constructor","max":8},
               {"type":"toggle","key":"done"},
               {"type":"timer","key":"focus","value":3662},
               {"type":"art","text":"orbit","key":"stars"},
               {"type":"clock"},
               {"type":"button","label":"切换","key":"choice","action":"cycle","options":["甲","乙"]},
               {"type":"text","text":"{choice}"}]}
            """;

    private static JSONObject design(String html) throws Exception {
        String tag = "<script type=\"application/json\" id=\"design\">";
        int from = html.indexOf(tag) + tag.length();
        return new JSONObject(html.substring(from, html.indexOf("</script>", from)));
    }

    private static void battery(MiniSpec spec) throws Exception {
        check(MiniExport.usesBattery(spec) && design(MiniExport.html(spec)).getBoolean("battery"),
                "battery feature and UI agree");
    }

    static void run() throws Exception {
        for (String example : MiniDesign.EXAMPLES) {
            MiniSpec spec = MiniSpec.parse(example);
            JSONObject rule = MiniExport.rule(spec);
            check((rule == null) == (spec.rule == null), "optional rule");
            if (rule != null) {
                JSONObject initial = (JSONObject)rule.remove("initial");
                check(initial.length() == spec.initial.size(), "rule defaults only");
                MiniSpec.Rule parsed = new MiniSpec.Rule(rule);
                check(parsed.describe("test").equals(spec.rule.describe("test")), "same action and message");
            }
            String html = MiniExport.html(spec);
            JSONObject data = design(html);
            check(data.getString("title").equals(spec.title), "example title");
            check(data.getJSONArray("blocks").length() == spec.blocks.size(), "all components");
            check(!html.contains("innerHTML") && !html.contains("eval("), "data only");
        }
        JSONArray many = new JSONArray();
        for (int i = 0; i < MiniSpec.MAX_BLOCKS; i++)
            many.put(new JSONObject().put("type", "text").put("text", "面板条目 " + i));
        MiniSpec expanded = MiniSpec.parse(new JSONObject().put("title", "分组").put("blocks", many).toString());
        check(design(MiniExport.html(expanded)).getJSONArray("blocks").length() == MiniSpec.MAX_BLOCKS,
                "full expanded component list survives export");
        String attack = "</script><img src=x onerror='throw 1'><!--";
        JSONObject doc = new JSONObject(FORM).put("subtitle", attack);
        doc.getJSONObject("initial").put("note", attack);
        doc.getJSONArray("blocks").getJSONObject(9).put("options", new JSONArray().put(attack).put("乙"));
        String html = MiniExport.html(MiniSpec.parse(doc.toString()));
        check(!html.contains("<img") && !html.contains("<!--") && !html.contains("<测试>"), "HTML escaped");
        JSONObject data = design(html);
        check(attack.equals(data.getString("subtitle")) && attack.equals(data.getJSONObject("initial").getString("note")),
                "literal text round trip");
        check(data.getJSONObject("initial").get("constructor").equals("2"), "initial integer as text");
        JSONArray blocks = data.getJSONArray("blocks");
        check(blocks.getJSONObject(1).getInt("value") == 1 && blocks.getJSONObject(3).getString("text").equals("{total}"),
                "default increment and metric");
        check(blocks.getJSONObject(9).getJSONArray("options").getString(0).equals(attack), "option round trip");
        check(!MiniExport.usesBattery(MiniSpec.parse(FORM)), "no battery by default");
        battery(MiniSpec.parse(FORM.replace("\"clock\"", "\"battery\"")));
        battery(MiniSpec.parse(FORM.replace("{choice}", "{battery}")));
        battery(MiniSpec.parse(FORM.replace("{bill}", "{battery}")));
        battery(MiniSpec.parse(FORM.replace("{constructor} /", "{battery} /")));
        for (String trigger : new String[]{"charging","unplugged","batteryLow","interval","daily","shake"}) {
            JSONObject rule = new JSONObject().put("trigger", trigger).put("value", 15)
                    .put("message","剩余 {battery}%").put("action", new JSONObject().put("action","add"));
            MiniSpec spec = MiniSpec.parse(new JSONObject(FORM).put("rule", rule).toString());
            battery(spec);
            check(MiniExport.rule(spec).getString("trigger").equals(trigger), "trigger round trip");
        }
    }

    /** Optional creativeUi test runs the generated HTML inside the real offline sandbox. */
    static void web(Instrumentation test) throws Exception {
        String html = MiniExport.html(MiniSpec.parse(FORM));
        TerminalActivity ui = (TerminalActivity) test.startActivitySync(
                new Intent(test.getTargetContext(), TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        AtomicReference<CodeView> current = new AtomicReference<>();
        AtomicReference<String> error = new AtomicReference<>(), saved = new AtomicReference<>();
        try {
            test.runOnMainSync(() -> {
                CodeView view = new CodeView(ui, error::set, saved::set);
                current.set(view);
                ui.setContentView(view);
                view.load(html + """
                        <script>
                        const q=s=>document.querySelector(s);
                        if(q('h1').textContent!=='日常 <测试>'||q('textarea').value!=='6.5')throw Error('initial');
                        const buttons=document.querySelectorAll('main button');
                        buttons[0].click();
                        if(q('progress').value!==3)throw Error('count');
                        function input(value){
                          q('textarea').value=value;q('textarea').dispatchEvent(new Event('input'));
                          buttons[1].click();
                        }
                        input('2+3');
                        if(q('.metric strong').textContent!=='请检查数字')throw Error('input as number only');
                        input('1');
                        if(q('.metric strong').textContent!=='0.66667')throw Error('calculation');
                        q('.toggle input').click();
                        if(q('.timer strong').textContent!=='1:01:02')throw Error('timer duration');
                        q('.timer').click();q('.timer').click();
                        q('.art').click();
                        buttons[4].click();buttons[4].click();
                        ee.set('complete',true);
                        </script>""", "{}");
            });
            JSONObject state = await(saved, error, "complete");
            JSONObject fields = state.getJSONObject("fields");
            check(fields.getString("choice").equals("乙"), "cycle");
            check(fields.getInt("constructor") == 3 && fields.getInt("done") == 1
                    && fields.getInt("stars") == 1 && fields.getLong("~focus") > 0, "stored fields");
            test.runOnMainSync(() -> current.get().load(html + """
                    <script>
                    const q=s=>document.querySelector(s);
                    if(q('textarea').value!=='1'||!q('input').checked||q('progress').value!==3)
                      throw Error('restore');
                    q('footer button').click();
                    if(q('progress').value!==3)throw Error('reset confirmation');
                    q('footer button').click();
                    if(q('textarea').value!=='6.5'||q('input').checked||q('progress').value!==2)
                      throw Error('reset');
                    ee.set('restored',true);
                    </script>""", state.toString()));
            check(await(saved, error, "restored").getJSONObject("fields").length() == 0, "reset storage");
            String linked = MiniExport.html(MiniSpec.parse("""
                    {"title":"计数","blocks":[{"type":"battery"},{"type":"metric","key":"times"},
                      {"type":"button","label":"加一","action":"add","key":"times"}],
                     "rule":{"trigger":"charging","action":{"action":"add","key":"times"}}}
                    """));
            test.runOnMainSync(() -> current.get().load(linked + """
                    <script>
                    const values=document.querySelectorAll('strong');
                    if(values[0].textContent!=='—')throw Error('battery should start disabled');
                    ee.runtime.on('saved',()=>{
                      if(values[0].textContent!=='73%'||values[1].textContent!=='4')throw Error('sync');
                      document.querySelector('main button').click();
                      ee.set('linked',true);
                    });
                    ee.set('watching',true);
                    </script>""", "{}"));
            await(saved, error, "watching");
            test.runOnMainSync(() -> {
                current.get().runtimeEvent('S', "{\"batteryAvailable\":true,\"battery\":0.73}");
                current.get().runtimeEvent('U', "{\"fields\":{\"times\":\"4\"}}");
                current.get().runtimeEvent('N', "{\"topic\":\"saved\"}");
            });
            check(await(saved, error, "linked").getJSONObject("fields").getInt("times") == 5,
                    "manual edit after background rule");
        } finally {
            test.runOnMainSync(() -> {
                if (current.get() != null) current.get().close();
                ui.finish();
            });
        }
    }

    private static JSONObject await(AtomicReference<String> saved, AtomicReference<String> error, String key)
            throws Exception {
        long deadline = SystemClock.uptimeMillis() + 15000;
        while (error.get() == null && SystemClock.uptimeMillis() < deadline) {
            String raw = saved.get();
            if (raw != null && new JSONObject(raw).optBoolean(key)) return new JSONObject(raw);
            SystemClock.sleep(40);
        }
        throw new AssertionError("Mini export sandbox " + key + " / " + error.get());
    }
}
