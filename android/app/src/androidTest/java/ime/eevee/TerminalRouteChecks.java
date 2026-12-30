package ime.eevee;

import android.content.Context;

import static ime.eevee.TerminalRoute.Kind.*;

/** No network, launches, service calls or persistent changes. */
final class TerminalRouteChecks {
    static void run(Context c) throws Exception {
        // Even an apparent document, app or other valid request must not leak pairing data.
        expect(PAIRING, "制作摄像头小应用，配对码 123456", "<html>adb pair 127.0.0.1:12345 123456</html>",
                "打开 adb connect 127.0.0.1:11111", "帮我adb pair 127.0.0.1:12345 123456", "无线调试：123456",
                "function draw(f) { /* 配对码 */ }");
        String longText = new String(new char[1501]).replace('\0', '字');
        expect(LONG, longText);
        String preset = FilterDesign.presets().get(0).encode();
        expect(IMPORT_FILTER, preset, "```json\n" + preset + "\n```");
        String effect = EffectDesigns.example(0).program.source;
        String wrapped = "```json\n" + effect + "\n```";
        expect(IMPORT_EFFECT, wrapped);
        EffectProgram.parse(TerminalRoute.document(wrapped));
        expect(CAMERA_CODE, "<!doctype html><html>悬浮球" + longText + "</html>",
                "<html><script>function draw(f) {}</script></html>");
        expect(IMPORT_EFFECT, "function draw(f) { /* 桌面时钟 */ }", "{\"title\":\"小组件\",\"layers\":[]}",
                "{\"source\":\"function draw(f) {}\"}");
        expect(MINI, MiniDesign.EXAMPLES[0], "```json\n" + MiniDesign.EXAMPLES[1] + "\n```");
        expect(OPEN, "打开计算器", "请帮我打开相机", "启动日历", "打开番茄钟", "打开应用 触点碎裂",
                "打开文件夹 下载", "<打开下载>", "打开文件夹 重力弹珠", "打开文件夹 暖色滤镜", "打开 http://example.org");
        expect(SENSORS, "打开传感器中心", "查看手机传感器列表");
        expect(ADB, "本机 ADB", "打开无线调试", "设置十分钟后自动熄屏", "查看屏幕 DPI",
                "帮我把自动息屏时间调到5分钟", "把屏幕亮度调为50%", "关闭蓝牙");
        for (DeviceAction action : DeviceAction.values()) expect(ADB, action.title);
        expect(GRAY, "我想让屏幕变成灰色");
        expect(CAMERA_CODE, "做一个跟随音乐跳舞的左侧边栏", "做个带窗口的便利贴", "悬浮窗可收起，展示常用应用",
                "设计一组图标跟着音乐动", "做两个联动窗口", "创建悬浮面板，拖动可以贴边");
        example(CAMERA_CODE, 5, "音乐律动侧边栏");
        expect(DESKTOP, "伊布桌面", "打开我的桌面");
        expect(CAMERA_CODE, "给桌面加一个下雨效果", "长按空白处弹出环形菜单", "重新设计整个伊布桌面，让背景是海洋");
        check("让桌面图标排成圆环，手指滑过泛起涟漪", false, CAMERA_CODE, -1);
        check("让桌面图标排成圆环，低音时向外弹开", true, CAMERA_CODE, -1);
        example(CAMERA_CODE, DesktopTask.DANCE, "桌面图标跳舞");
        check("让桌面图标跟着音乐跳舞。", false, CAMERA_CODE, DesktopTask.DANCE);
        check("让桌面图标跟着音乐跳舞。", true, CAMERA_CODE, -1);
        example(CAMERA_CODE, DesktopTask.ORBIT, "星环引力");
        example(CAMERA_CODE, DesktopTask.FLOAT, "浮力实验室");
        example(CAMERA_CODE, DesktopTask.COMPASS, "星轨罗盘");
        expect(CAMERA_CODE, "长按桌面空白处呼出环形菜单", "双击桌面切换配色", "长按图标显示应用快捷方式");
        expect(CAMERA_CODE, "做一个可交互的 3D 桌面", "把我的桌面变成水族箱，气泡随倾斜和音乐浮动");
        for (String request : new String[]{"让桌面变成海底世界。", "做一个海底世界桌面！"}) {
            expect(CAMERA_CODE, request);
            if (!CodeBook.desktopPrompt(request, "")) throw new AssertionError("缺少对应的桌面生成提示");
        }
        example(CAMERA_CODE, SynthBus.EXAMPLE, "声音合成器");
        check("给桌面图标加水滴音效", true, CAMERA_CODE, -1);
        check("给烟花特效加上爆炸音效", true, VISUAL, -1);
        check("让屏幕下雨，并合成雨声", false, VISUAL, -1);
        check("用手机的倾斜角度控制钢琴音高", true, CAMERA_CODE, -1);
        expect(FILTER, "打开滤镜中心", "给屏幕加个暖色滤镜", "ADB 增强调色模式", "随光照变化的护眼滤镜");
        expect(CAMERA_CODE, "做一个用摄像头识别手势的小游戏", "相机手势追踪", "用手势识别控制小球",
                "写个独立应用做记账", "设计一个音频可视化网页应用");
        expect(CODE_EDITOR, "进入自由编程", "打开 EEVEE Runtime", "编辑 HTML 源码");
        expect(MINI_EDITOR, "小应用编辑器", "打开小应用中心");
        expect(OPEN, "打开文件夹 Runtime", "打开应用 Runtime");
        expect(MINI, "给我做一个计算器", "桌面时钟", "创建一个桌面日历小组件", "做个悬浮计数器",
                "每隔半小时提醒喝水", "摇一摇提醒我休息", "电量很低时自动提醒", "做个自动化任务");
        expect(VISUAL, "摇晃手机出现烟花特效", "用陀螺仪控制水面涟漪", "让屏幕下蓝色的雪",
                "把重力弹珠改成下雪特效");
        expect(SCRIPT, "统计文本里每个单词出现的次数", "帮我写个脚本查看电池温度", "用 Python 处理传感器数据");
        expect(SCRIPT, "名单去重后排序。", "提取所有邮箱地址", "把 CSV 转换成 JSON");
        expect(VISUAL, "画粒子图层…", "设计粒子图层，背景有小星星");
        expect(PLAN, "做个帮我决定晚餐吃什么的转盘", "给我一个记录猫咪喝水量的本子。");
        check("给我一个记录猫咪喝水量的本子。", false, PLAN, -1);
        check("试试星环引力…", true, CAMERA_CODE, DesktopTask.ORBIT);
        check("打开文件夹 粒子图层。", true, OPEN, -1);
        if (TerminalRoute.visual().kind != VISUAL) throw new AssertionError("感应特效草稿路由");
        checkPlanner();
        checkRevision(c);

        for (CreativeExample scene : CreativeExample.values()) example(CREATIVE_EXAMPLE, scene.ordinal(), scene.title);
        for (int i = 0; i < EffectDesigns.NAMES.length; i++) example(DESIGN_EXAMPLE, i, EffectDesigns.NAMES[i]);
        for (int i = 0; i < TaskBook.NAMES.length; i++) example(TASK_EXAMPLE, i, TaskBook.NAMES[i]);
        for (int i = 0; i < MiniDesign.EXAMPLES.length; i++) example(MINI, i, MiniSpec.parse(MiniDesign.EXAMPLES[i]).title);
        for (int i = 0; i < CodeBook.EXAMPLES.length; i++)
            example(CAMERA_CODE, i, CodeBook.title(CodeBook.example(c, CodeBook.EXAMPLES[i])));
        check("我想让屏幕点击位置出现碎裂特效", false, DESIGN_EXAMPLE, 0);
        check("我想让屏幕点击位置出现碎裂特效", true, VISUAL, -1);
        check("让屏幕下雨", true, TASK_EXAMPLE, 0);
        check("喂鱼", true, CREATIVE_EXAMPLE, CreativeExample.LAGOON.ordinal());
    }

    private static void checkRevision(Context c) throws Exception {
        TaskBook.Entry base = TaskBook.sample(0);
        android.os.Bundle history = TaskRevision.history(null, java.util.Collections.emptyList());
        history.putString("base", base.encode());
        android.content.Intent input = TerminalCompose.open(c, "慢一点").putExtra("revision", history);
        TerminalCompose edit = TerminalCompose.from(input);
        if (edit == null || !edit.offline() || !base.title.equals(edit.title))
            throw new AssertionError("offline revision handoff");
        android.content.Intent draft = edit.generate(c, input.getStringExtra(TerminalCompose.DRAFT), null, null);
        TaskBook.Entry revised = TaskBook.Entry.decode(draft.getStringExtra("version"));
        if (revised == null || revised.id.equals(base.id) || Math.abs(revised.speed - .7f) > .01f
                || base.speed != 1 || !"慢一点".equals(draft.getStringExtra("request")))
            throw new AssertionError("revision must return a separate draft");
    }

    private static void checkPlanner() throws Exception {
        for (String local : new String[]{"打开设置", "打开文件夹 Runtime", "查看屏幕 DPI", "打开滤镜中心",
                "进入自由编程", "小应用编辑器", "配对码 123456", "让屏幕下雨", "重力弹珠",
                MiniDesign.EXAMPLES[0], "<html>demo</html>"}) {
            if (TerminalPlanner.creates(TerminalRoute.pick(local, true), local))
                throw new AssertionError("local action sent to AI " + local);
        }
        generation("给我一个记录猫咪喝水量的本子", null);
        generation("给我做一个计算器", null);
        generation("给屏幕加个暖色滤镜", TerminalPlanner.Target.FILTER);
        generation("让桌面图标排成圆环，低音时向外弹开", TerminalPlanner.Target.DESKTOP);
        generation("做一个跟随音乐跳舞的左侧边栏", TerminalPlanner.Target.WINDOW);
        generation("做个悬浮窗，和桌面图标联动", TerminalPlanner.Target.RUNTIME);
        generation("做一个用摄像头识别手势的小游戏", TerminalPlanner.Target.APP);
        generation("每隔半小时提醒喝水", TerminalPlanner.Target.MINI);
        generation("摇晃手机出现烟花特效", TerminalPlanner.Target.EFFECT);
        generation("名单去重后排序。", TerminalPlanner.Target.SCRIPT);
        for (TerminalPlanner.Target target : TerminalPlanner.Target.values()) {
            if (TerminalPlanner.Target.parse(" " + target.name() + "\n") != target)
                throw new AssertionError("创作方式识别失败");
        }
        // Only a single known draft type can reach a generator. Never execute a model's answer.
        for (String raw : new String[]{null, "", "ADB", "OPEN", "执行关机", "APP\n打开微信",
                "WINDOW SCRIPT", "script", "DESKTOP.", "{\"type\":\"APP\"}", "<html>APP</html>"}) {
            try {
                TerminalPlanner.Target.parse(raw);
                throw new AssertionError("错误接受了创作方式 " + raw);
            } catch (java.io.IOException expected) { /* rejected */ }
        }
    }

    private static void generation(String command, TerminalPlanner.Target expected) {
        TerminalRoute route = TerminalRoute.pick(command, true);
        if (!TerminalPlanner.creates(route, command) || TerminalPlanner.direct(route, command) != expected)
            throw new AssertionError("wrong generation path " + command);
    }

    private static void expect(TerminalRoute.Kind kind, String... commands) {
        for (String command : commands) check(command, true, kind, -1);
    }

    private static void example(TerminalRoute.Kind kind, int index, String title) {
        check(title, true, kind, index);
        check("请帮我打开" + title, false, kind, index);
    }

    private static void check(String command, boolean configured, TerminalRoute.Kind kind, int index) {
        TerminalRoute actual = TerminalRoute.pick(command, configured);
        if (actual.kind != kind || actual.index != index || actual.label.trim().isEmpty())
            throw new AssertionError(command.substring(0, Math.min(command.length(), 40)) + " → "
                    + actual.kind + "/" + actual.index + ", expected " + kind + "/" + index);
    }
}
