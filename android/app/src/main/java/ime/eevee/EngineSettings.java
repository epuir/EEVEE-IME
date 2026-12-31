package ime.eevee;

import android.app.Activity;
import android.content.Context;
import android.content.SharedPreferences;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;

/** Immutable per-job policy. A later settings change must not increase an approved request budget. */
final class EngineSettings {
    static final int COMMAND = 24000, MAX_PARALLEL = 6;
    static final String PREF = "generation_preferences";
    private static final ThreadLocal<EngineSettings> JOB = new ThreadLocal<>();
    final int tokens, waitMinutes, idleMinutes, history, rounds, repairs, parallel, capacity;
    final boolean thinking, stream, incremental, trial, originals;
    private EngineSettings(SharedPreferences p) {
        tokens = number(p,"tokens",0,0,131072);
        waitMinutes = number(p,"wait",30,10,120);
        idleMinutes = number(p,"idle",5,2,20);
        history = number(p,"history",8,1,32);
        rounds = number(p,"rounds",6,1,24);
        repairs = Math.min(rounds - 1,number(p,"repairs",1,0,3));
        parallel = number(p,"parallel",3,1,MAX_PARALLEL);
        capacity = number(p,"capacity",40,10,100);
        thinking = p.getBoolean("thinking",false);
        stream = p.getBoolean("stream",true);
        incremental = p.getBoolean("incremental",true);
        trial = p.getBoolean("trial",true);
        originals = p.getBoolean("originals",true);
    }
    static EngineSettings get(Context c) {
        EngineSettings active = JOB.get();
        return active != null ? active : new EngineSettings(c.getSharedPreferences(PREF,0));
    }
    static void enter(EngineSettings settings) { JOB.set(settings); }
    static void leave() { JOB.remove(); }
    private static int number(SharedPreferences prefs,String key,int def,int min,int max) {
        return Math.min(max,Math.max(min,prefs.getInt(key,def)));
    }
    String budget(boolean plan) {
        return "本次最多 " + (rounds + (plan ? 1 : 0)) + " 次 AI 请求"
                + (plan ? "，含 1 次创作方式判断" : "")
                + (repairs == 0 ? "，自动修复已关。" : "，其中最多修复 " + repairs + " 次。")
                + (trial ? "应用、桌面和绘图特效会在本机用空白数据离线试跑，禁用硬件和系统操作。"
                    + (repairs > 0 ? "试跑反馈仅含错误类别和行号。" : "") : "");
    }
    String localHistory(boolean edit) {
        return edit && originals ? "成功后本机记录会保留修改前原稿。" : "";
    }

    static void show(Activity ui) {
        SharedPreferences p = ui.getSharedPreferences(PREF,0);
        ActionSheet s = new ActionSheet(ui);
        s.title("生成设置","适用于之后提交的任务",false);
        s.section("续写与修改","按请求计费");
        LinearLayout tasks = s.group();
        choose(s,tasks,p,"rounds","每个任务的请求上限","含首段、续写和修复，另计自动分类",6," 次",1,3,6,12,24);
        toggle(s,tasks,p,"trial","离线试运行","用模拟输入检查启动、翻页和绘制，不调用设备",true);
        choose(s,tasks,p,"repairs","自动修复","格式、语法及试运行错误，共用上面的请求上限",1," 次",0,1,2,3);
        toggle(s,tasks,p,"incremental","优先局部修改","按文件和片段修改，原版保留",true);
        toggle(s,tasks,p,"originals","保留修改前原稿","AI 修改成功后随生成记录保存在本机，便于回滚",true);
        s.note("任务中断后可从本机草稿续写。每次续写或修复都可能产生费用。选 1 次可关闭自动续写和修复。");
        s.section("模型与上下文","");
        LinearLayout model = s.group();
        choose(s,model,p,"tokens","单次输出预算","按模型选择，过高可能被服务拒绝",0,"",0,4096,8192,16384,32768,65536,131072);
        toggle(s,model,p,"thinking","DeepSeek 深度思考","需要模型支持，可能增加等待和费用",false);
        toggle(s,model,p,"stream","流式接收","OpenAI、DeepSeek 和兼容接口",true);
        s.note("AIOA 的流式选项在 AI 服务里设置，输出预算由服务决定。");
        choose(s,model,p,"history","聊天历史上限","仅在对话中勾选附带历史后生效",8," 轮",1,3,5,8,16,32);
        s.section("等待与并发","并发仅限创作任务");
        LinearLayout timing = s.group();
        choose(s,timing,p,"idle","无正文进展", "持续输出时重新计时",5," 分钟",2,5,10,15,20);
        choose(s,timing,p,"wait","单次请求最长等待","达到上限后保留已有进度",30," 分钟",10,20,30,60,120);
        choose(s,timing,p,"parallel","同时生成","并发过高可能触发服务限流",3," 个",1,2,3,4,5,6);
        choose(s,timing,p,"capacity","未完成任务总数","包括正在生成和排队的任务",40," 个",10,20,40,60,100);
        s.primary("完成",s::dismiss);
        s.show();
    }

    private static void toggle(ActionSheet s,LinearLayout group,SharedPreferences prefs,String key,
                               String name,String hint,boolean def) {
        LinearLayout row = label(s,group,name,hint);
        Switch sw = new Switch(s.ui);
        sw.setChecked(prefs.getBoolean(key,def));
        sw.setContentDescription(name);
        sw.setOnCheckedChangeListener((v,b) -> prefs.edit().putBoolean(key,b).apply());
        row.addView(sw);
        s.clickable(row,android.graphics.Color.TRANSPARENT,sw::toggle);
    }
    private static LinearLayout label(ActionSheet s,LinearLayout group,String name,String hint) {
        LinearLayout row = s.item(group);
        row.setPadding(s.dp(12),s.dp(10),s.dp(10),s.dp(10));
        LinearLayout labels = new LinearLayout(s.ui);
        labels.setOrientation(LinearLayout.VERTICAL);
        labels.addView(s.text(name,15,s.ink,true));
        s.add(labels,s.text(hint,12,s.muted,false),3);
        row.addView(labels,s.flex(0));
        return row;
    }
    private static String format(int n,String suffix) {
        return n == 0 ? (suffix.isEmpty() ? "自动" : "关") : n + suffix;
    }
    private static void choose(ActionSheet s,LinearLayout group,SharedPreferences prefs,String key,
                               String name,String hint,int def,String suffix,int... choices) {
        LinearLayout row = label(s,group,name,hint);
        TextView current = s.text(format(prefs.getInt(key,def),suffix) + "  ›",14,s.accent,true);
        row.addView(current);
        s.clickable(row,android.graphics.Color.TRANSPARENT,() -> {
            ActionSheet pick = new ActionSheet(s.ui);
            pick.title(name,hint,false);
            int selected = prefs.getInt(key,def);
            for (int n : choices) {
                String value = format(n,suffix);
                pick.add(pick.body,pick.button(value,n == selected,() -> {
                    prefs.edit().putInt(key,n).apply();
                    current.setText(s.ui.getString(R.string.generation_value,value));
                    pick.dismiss();
                }),6);
            }
            pick.show();
        });
    }
}
