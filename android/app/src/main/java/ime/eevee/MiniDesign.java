package ime.eevee;

import android.appwidget.AppWidgetManager;
import android.content.Context;

import java.io.IOException;

/** Examples use the exact same component grammar as AI output and user edits. */
final class MiniDesign {
    static final String[] EXAMPLES = {
        """
        {"title":"口袋鱼缸","kind":"float","color":"#126D80","subtitle":"轻触鱼缸，给它们投一份饲料",
         "blocks":[{"type":"art","text":"fish","key":"food"},
         {"type":"text","text":"今天投喂了 {food} 次"},
         {"type":"button","label":"投食 +1","action":"add","key":"food"},
         {"type":"button","label":"新的一天","action":"reset","key":"food"}]}
        """,
        """
        {"title":"喝水计划","kind":"widget","color":"#2672BF","subtitle":"每天 8 杯，慢慢喝",
         "blocks":[{"type":"metric","label":"今日进度","key":"cups","text":"{cups} / 8 杯"},
         {"type":"progress","key":"cups","max":8},
         {"type":"button","label":"喝一杯","action":"add","key":"cups"},
         {"type":"button","label":"清零","action":"reset","key":"cups"}]}
        """,
        """
        {"title":"聚餐平摊","kind":"app","color":"#197554","subtitle":"输入账单和人数，算算每人要付多少",
         "initial":{"people":"2","share":"—"},
         "blocks":[{"type":"input","key":"bill","label":"总金额（元）"},
         {"type":"input","key":"people","label":"用餐人数"},
         {"type":"button","label":"计算人均","key":"share","action":"calc","text":"{bill} / {people}"},
         {"type":"metric","label":"每人应付（元）","key":"share"}]}
        """,
        """
        {"title":"摇一摇抽签","kind":"automation","color":"#934B70","subtitle":"今天吃什么？可以点按，也能启用摇动抽签",
         "initial":{"meal":"等你抽签"},
         "blocks":[{"type":"metric","label":"今日菜单","key":"meal"},
         {"type":"button","label":"抽一次","action":"pick","key":"meal","options":["鲜虾云吞","寿喜锅","番茄牛腩","牛肉面","椒麻鸡"]}],
         "rule":{"trigger":"shake","action":{"action":"pick","key":"meal","options":["鲜虾云吞","寿喜锅","番茄牛腩","牛肉面","椒麻鸡"]},"message":"这次抽到 {meal}"}}
        """,
        """
        {"title":"专注一刻","kind":"float","color":"#5A4EAB","subtitle":"轻点计时，长按归零。计时结束不响铃。",
         "blocks":[{"type":"timer","label":"专注","key":"focus","value":1500},
         {"type":"text","text":"已完成 {rounds} 轮"},
         {"type":"button","label":"完成一轮","action":"add","key":"rounds"},
         {"type":"button","label":"重置计时","action":"reset","key":"focus"}]}
        """,
        """
        {"title":"起身走走","kind":"automation","color":"#B05C29","subtitle":"间隔提醒，休息时可以停止任务",
         "blocks":[{"type":"metric","label":"累计提醒","key":"times","text":"{times} 次"},
         {"type":"button","label":"清零","action":"reset","key":"times"}],
         "rule":{"trigger":"interval","value":1800,"message":"放松肩颈，起来走两步吧","action":{"key":"times","action":"add"}}}
        """,
        """
        {"title":"今日三件事","kind":"app","color":"#5F699C","subtitle":"写下重要的三件事，完成一项就勾选一项",
         "blocks":[{"type":"input","label":"第一件事","key":"a"},{"type":"toggle","label":"已完成第一件","key":"doneA"},
         {"type":"input","label":"第二件事","key":"b"},{"type":"toggle","label":"已完成第二件","key":"doneB"},
         {"type":"input","label":"第三件事","key":"c"},{"type":"toggle","label":"已完成第三件","key":"doneC"}]}
        """,
        """
        {"title":"窗台盆栽","kind":"widget","color":"#417840","subtitle":"每完成一个小目标，浇一次水",
         "blocks":[{"type":"art","text":"plant","key":"drops"},
         {"type":"metric","key":"drops","text":"{drops} 滴水"},
         {"type":"progress","key":"drops","max":12},
         {"type":"button","label":"浇水","action":"add","key":"drops"},
         {"type":"button","label":"重新种","action":"reset","key":"drops"}]}
        """
    };

    static String prompt(Context context, String command, String kind, MiniSpec base) {
        boolean motion = Signal.ACCEL.supported(context);
        boolean pin;
        try { pin = AppWidgetManager.getInstance(context).isRequestPinAppWidgetSupported(); }
        catch (RuntimeException unavailable) { pin = false; }
        return protocol(command, kind, base, motion, pin);
    }

    static String protocol(String command, String kind, MiniSpec base, boolean motion, boolean pin) {
        return """
                伊布 Android 小应用设计协议。返回一个完整 JSON 对象，禁止 Markdown、HTML、JS、脚本、权限请求、意图、网址、外部控制和额外字段。
                顶层 title 1..26 字、kind 为 app 独立页/float 悬浮/widget 桌面/automation 自动化、color 为 #RRGGBB、blocks 数组 1..64 项。完整 JSON 最多 48000 字符。
                可选 subtitle 72 字内、initial 初始变量对象、rule 单条规则。用户会单独预览、保存和确认启动。不要把个人信息写入设计。
                变量 key 用字母开头的英文标识符，最长24位，只含字母数字下划线。变量共享，值为整数或文本。可在 text 中用 {变量名}，如 {n}，缺省显示 0。只读 {time} {date} {battery}。不用 null、浮点数字面量或布尔值。
                每项必须有 type。可选 label 标题、key 变量名。只选需要的组件，布局自上而下，相邻按钮可成行。
                text 用 text 展示文案，metric 用 text 展示突出数值默认 {key对应的变量名}。progress 绑定 key 和正整数 max。clock、battery 自动显示。
                input 输入框用 label 提示、key 保存；toggle 开关用 key 切换0/1。timer 用 key、value 秒数1..86400，轻触开始暂停，长按复位，无后台响铃。
                art 的 text 仅 fish/plant/orbit，轻触默认给 key 加一。button 必须有 label、action、key。动作只能修改本作品的状态。
                action 可选 add 加整数 value（默认1，可为负），set 写入 text（支持插值）或整数 value，reset 恢复该变量初值，toggle 切换，random 从 value 到 max 随机整数，
                pick 随机抽取或 cycle 顺序切换 options（2..64项短文本），calc 将 text 四则运算结果保存到 key，公式只允许数字、{变量}、括号和 + - * / %，例如 {total}/{people}。
                automation 必须有 rule，其他类型可附带一条。rule 包含 trigger、按需 value、可选 message 提醒文案（可插值，100字内），可选 action 对象（与 button 使用同样字段，省略 type、label）。提醒和动作至少一个。
                触发器 interval 间隔10..86400秒、daily 每日当地时间从午夜算起0..1439分钟、batteryLow 电量降至1..99、charging 插电、unplugged 拔电
                """ + (motion ? "、shake 摇动。" : "。没有摇动能力，必要时用手动按钮。")
                + (pin ? "支持申请固定桌面组件。" : "桌面组件需到桌面长按手动添加。")
                + "桌面展示摘要及快捷按钮，完整输入在独立页。悬浮需用户授权，仅做紧凑卡片。自动化需手动开启，可能延迟。不要承诺精确闹钟或控制其他应用。\n"
                + (kind.isEmpty() ? "按需求自动选 kind。" : "用户已选择 kind=" + kind + "。")
                + "\n格式参考\n" + EXAMPLES[1] + EXAMPLES[5]
                + (base == null ? "" : "\n请在现有设计上修改，保留其他细节，返回完整设计\n" + base.source)
                + "\n创作需求\n" + command;
    }

    static MiniSpec checked(String answer, String kind, boolean motion) throws IOException {
        MiniSpec document = MiniSpec.parse(answer);
        if (!kind.isEmpty() && !document.kind.equals(kind)) throw new IOException("生成的用途与所选类型不同，请重新生成或选自动");
        if (!motion && document.rule != null && "shake".equals(document.rule.trigger))
            throw new IOException("本机未检测到加速度计，请把摇动触发换成其他条件");
        return document;
    }
}
