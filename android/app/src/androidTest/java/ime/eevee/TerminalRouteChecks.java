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
        expect(PLAN, longText, new String(new char[EngineSettings.COMMAND]).replace('\0', '字'));
        expect(LONG, new String(new char[EngineSettings.COMMAND+1]).replace('\0', '字'));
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
                "帮我把自动息屏时间调到5分钟", "关闭蓝牙");
        expect(CAMERA_CODE, "把屏幕亮度调为50%", "做一个红外遥控器");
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
        checkPager(c);
        checkPageTransforms(c);
        checkLiveDesktop(c);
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
                "每隔半小时提醒喝水", "摇一摇提醒我休息", "电量很低时自动提醒");
        expect(CAMERA_CODE, "做个自动化任务","晚上回家并且插电后降低亮度", "控制中心磁贴一键进入游戏模式");
        for (String request : new String[]{"用代码写一个能互动的桌面小组件", "把悬浮窗做成可拖动桌面小组件",
                "做一个在桌面小组件里运行的下雨特效", "把悬浮窗转成主屏小组件", "用 HTML 做个 3D 桌面小组件",
                "让小组件跟着音乐跳动", "做一个倾斜手机控制水流的主屏小组件", "给桌面小组件接入摄像头和陀螺仪",
                "做一个会发声的风铃小组件", "用摄像头、传感器和声音合成器写一个伊布桌面小组件"}) {
            expect(CAMERA_CODE, request);
            generation(request, TerminalPlanner.Target.APP);
            String prompt = CodeBook.prompt(c,request,"");
            if (!prompt.contains("eevee-widget") || !prompt.contains("ResizeObserver") || !prompt.contains("ee.set")
                    || !prompt.contains("ee.onMusic") || !prompt.contains("ee.onSensors") || !prompt.contains("ee.onCamera")
                    || !prompt.contains("ee.sound.enabled") || !prompt.contains("ee.sound.play") || !prompt.contains("互动设置")
                    || prompt.contains("micAvailable") || prompt.contains("speedMps") || prompt.contains("f.faces")
                    || prompt.contains("ee.onDesktop") || prompt.contains("ee.window(") || prompt.contains("eevee-runtime"))
                throw new AssertionError("交互小组件提示 " + request);
        }
        String tagged = "<html><head><meta name='eevee-widget'></head><body>旧图案</body></html>";
        String revised = CodeBook.prompt(c,"改成星空蓝",tagged);
        if (!revised.contains("ResizeObserver") || !revised.contains(tagged)) throw new AssertionError("小组件修改保留宿主");
        String tidal = CodeBook.example(c, "tidal-widget");
        String addCamera = CodeBook.prompt(c, "再加上摄像头取景", tidal);
        if (!"律动星海".equals(CodeBook.title(tidal)) || !tidal.contains("ee.onMusic") || !tidal.contains("ee.onSensors")
                || !tidal.contains("ee.sound.play") || !addCamera.contains(tidal) || !addCamera.contains("互动设置")
                || !addCamera.contains("ee.onCamera") || addCamera.contains("eevee-runtime"))
            throw new AssertionError("律动星海追加相机时保留小组件宿主");
        generation("创建桌面日历小组件", TerminalPlanner.Target.MINI);
        generation("给主屏时钟小组件四周画粒子特效", TerminalPlanner.Target.DESKTOP);
        generation("给主屏时钟小组件四周画随音乐跳动的光环", TerminalPlanner.Target.DESKTOP);
        generation("把桌面小组件改成可收起的悬浮窗", TerminalPlanner.Target.WINDOW);
        expect(MINI, "做个摇晃时提醒我喝水的小组件");
        expect(SCRIPT, "用 Python 处理小组件的传感器数据");
        expect(OPEN,"打开应用 动画小组件", "打开应用 音乐小组件");
        expect(PAIRING,"用代码写一个小组件，配对码 123456");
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

    private static void checkPager(Context c) throws Exception {
        String request = "把分页指示器改成流星，滑动带尾迹";
        for (String text : new String[]{request, "让桌面底部的小圆点跟手滑动", "重新设计桌面的分页指示器",
                "重绘主屏底部的翻页圆点", "把分页指示器画成粒子图层", "给主屏分页点加波纹动画"}) {
            generation(text, TerminalPlanner.Target.DESKTOP);
            if (DesktopTask.redesign(text) || !CodeBook.desktopPrompt(text, "") || !DesktopTask.pagerRequest(text))
                throw new AssertionError("分页指示器应当叠加到当前桌面 " + text);
        }
        String source = "<html><head><meta name='eevee-desktop'><meta name='eevee-base'></head><body>"
                + "<script>ee.onDesktop(f=>[]); ee.onPager((ctx,p,f)=>ctx.fillRect(p.activeX,p.cy,2,2));</script></body></html>";
        String layer = DesktopTask.generated(c, request, "", source);
        if (!DesktopTask.usesPager(layer) || DesktopTask.baseSource(layer) || !layer.contains("eevee-layer"))
            throw new AssertionError("模型不能把分页功能升级为基础场景");
        for (String prompt : new String[]{CodeBook.prompt(c,request,""), CodeBook.prompt(c,"尾迹短一点",layer)}) {
            if (!prompt.contains("ee.onPager") || !prompt.contains("p.activeX") || !prompt.contains("p.dots")
                    || !prompt.contains("p.position") || !prompt.contains("p.progress") || !prompt.contains("p.demo")
                    || !prompt.contains("ee.onDesktop(f=>[])") || !prompt.contains("eevee-layer"))
                throw new AssertionError("缺少桌面分页绘制协议");
        }
        try {
            DesktopTask.generated(c,request,"","<html><script>ee.onDesktop(f=>[])</script></html>");
            throw new AssertionError("漏写指示器回调的作品不能替换原作品");
        } catch (java.io.IOException expected) { /* Preserve the original. */ }
        for (String text : new String[]{"网页分页指示器", "给App的分页指示器加动画", "帮我写一个独立应用，轮播图下带分页圆点",
                "给小组件内部的分页指示器加动画", "做个有翻页指示器的悬浮窗", "桌面图标右上角的通知小圆点"}) {
            if (DesktopTask.pagerRequest(text)) throw new AssertionError("不应更改主屏分页 " + text);
        }
        generation("给桌面小组件内部的分页指示器加动画", TerminalPlanner.Target.APP);
        generation("做一个网页应用，轮播图下带分页指示器", TerminalPlanner.Target.APP);
        expect(OPEN,"打开应用 分页指示器");
        expect(PAIRING,"分页指示器 配对码 123456");
    }

    private static void checkPageTransforms(Context c) throws Exception {
        String request = "伊布桌面左右滑动换页 3D 立方体翻转";
        for (String text : new String[]{request, "把桌面转场改成卡片堆叠", "3D立方体翻页", "重新设计桌面的换页动画",
                "让主屏页面切换时缩放", "给滑屏动画加透视", "重绘桌面左右滑动的动画", "桌面的左右滑动改成3D立方体",
                "左右滑动时让桌面像立方体旋转","桌面换页时让图标和小组件一起翻转", "桌面左右切换像 3D 立方体"}) {
            generation(text, TerminalPlanner.Target.DESKTOP);
            if (DesktopTask.redesign(text) || !CodeBook.desktopPrompt(text, "") || !DesktopTask.pageTransformRequest(text)
                    || DesktopTask.pagerRequest(text)) throw new AssertionError("整页转场应作为桌面叠加功能 " + text);
        }
        String base = "<html><head><meta name='eevee-desktop'><meta name='eevee-base'></head><body>"
                + "<script>ee.onDesktop(f=>[]); ee.onPageTransform(p=>({x:p.position}));</script></body></html>";
        String layer = DesktopTask.generated(c,request,"",base);
        if (!DesktopTask.usesPageTransform(layer) || DesktopTask.baseSource(layer) || !layer.contains("eevee-layer"))
            throw new AssertionError("整页转场不应替换基础桌面");
        for (String prompt : new String[]{CodeBook.prompt(c,request,""), CodeBook.prompt(c,"改用折扇",layer),
                CodeBook.prompt(c,"使用 EEVEE Runtime 实现 3D 立方体翻页","")}) {
            if (!prompt.contains("ee.onPageTransform") || !prompt.contains("p.incoming") || !prompt.contains("p.position")
                    || !prompt.contains("p.direction") || !prompt.contains("pivotX") || !prompt.contains("rotationY")
                    || !prompt.contains("duration") || !prompt.contains("ease") || !prompt.contains("eevee-layer"))
                throw new AssertionError("缺少整页转场协议");
        }
        String both = "桌面换页动画用立方体，同时让分页圆点发光";
        String prompt = CodeBook.prompt(c,both,"");
        if (!prompt.contains("ee.onPageTransform(") || !prompt.contains("ee.onPager("))
            throw new AssertionError("应同时提供转场与指示器协议");
        String withPager = base.replace("</script>", "ee.onPager(()=>false);</script>");
        DesktopTask.generated(c,both,"",withPager);
        for (String partial : new String[]{base, withPager.replace("onPageTransform","onOther")}) {
            try {
                DesktopTask.generated(c,both,"",partial);
                throw new AssertionError("缺少转场或指示器回调时应保留原作品");
            } catch (java.io.IOException expected) { /* Preserve the original. */ }
        }
        for (String text : new String[]{"给翻页圆点加3D旋转", "分页指示器的翻页动画", "左滑翻页，右滑打开抽屉",
                "让桌面图标 3D 旋转", "给网站轮播图做立方体翻页", "App 里的换页动画", "悬浮窗内部做翻页动画",
                "做个有 3D 翻页效果的小组件", "主屏双指滑动翻页"}) {
            if (DesktopTask.pageTransformRequest(text)) throw new AssertionError("不应接管主屏转场 " + text);
        }
        generation("给桌面小组件内部做 3D 翻页动画", TerminalPlanner.Target.APP);
        generation("做一个网页应用，轮播图用 3D 立方体翻页", TerminalPlanner.Target.APP);
        expect(OPEN, "打开应用 立方体翻页");
        expect(PAIRING, "3D换页动画 配对码 123456");
    }

    private static void checkLiveDesktop(Context c) throws Exception {
        String turn = "逐帧控制桌面翻页，前后两页面随手指扭动";
        String shader = "给主屏用 AGSL 着色器渲染夜空，翻页时用着色器折射波纹";
        String physics = "桌面布局用弹簧约束，拖动图标带出惯性";
        for (String text : new String[]{turn,shader,physics,"自定义主屏交互","左右换页逐帧渲染",
                "ee.onPageFrame 自定义上一页和下一页","写一个桌面 shader","让主屏上的粒子图层随物理力场移动"}) {
            generation(text, TerminalPlanner.Target.DESKTOP);
            if (!CodeBook.desktopPrompt(text,"") || DesktopTask.redesign(text))
                throw new AssertionError("应该添加可编程桌面功能 " + text);
        }
        String body="<html><head><meta name='eevee-desktop'><meta name='eevee-base'></head><body>"
                + "<script>ee.onDesktop(f=>({scene:ee.physics().layout(f,()=>({})),uniforms:[1,2,3,4]}));";
        String end="</script></body></html>";
        String live=body + "ee.onPageFrame((p,f)=>({dy:Math.sin(p.progress*Math.PI)*f.tiltY*.1}));" + end;
        String gl=body + "ee.desktopShader({page:'half4 main(float2 xy){return content.eval(xy);}'});" + end;
        for (String doc : new String[]{live,gl}) {
            String layer=DesktopTask.generated(c,turn,"",doc);
            if (!DesktopTask.usesLivePage(layer) || DesktopTask.usesPageTransform(layer) || DesktopTask.baseSource(layer))
                throw new AssertionError("逐帧程序无需额外声明静态翻页，也不能替换基础桌面");
        }
        DesktopTask.generated(c,shader,"",gl);
        for (String cmd : new String[]{turn,shader}) {
            try {
                DesktopTask.generated(c,cmd,"",body+"ee.onPageTransform(p=>({x:p.position}));"+end);
                throw new AssertionError("静态曲线不满足逐帧/着色器要求");
            } catch (java.io.IOException expected) { /* Preserve the original. */ }
        }
        for (String prompt : new String[]{CodeBook.prompt(c,turn,""),CodeBook.prompt(c,"减小幅度",live)})
            if (!prompt.contains("ee.onPageFrame") || !prompt.contains("f.turn") || !prompt.contains("velocity"))
                throw new AssertionError("缺少实时翻页协议");
        for (String prompt : new String[]{CodeBook.prompt(c,shader,""),CodeBook.prompt(c,"改成绿色",gl),
                CodeBook.prompt(c,"用 EEVEE Runtime "+shader,"")})
            if (!prompt.contains("ee.desktopShader") || !prompt.contains("uData") || !prompt.contains("content.eval")
                    || !prompt.contains("f.shader") || !prompt.contains("AGSL"))
                throw new AssertionError("缺少原生着色器协议");
        String p=CodeBook.prompt(c,physics,"");
        if (!p.contains("sim.layout") || !p.contains("sim.pointer") || !p.contains("force:") || !p.contains("links:"))
            throw new AssertionError("缺少物理布局协议");
        if (CodeBook.prompt(c,"只给主屏分页圆点发光","").contains("ee.desktopShader"))
            throw new AssertionError("纯指示器不需要着色器协议");
        generation("给桌面小组件内部写一个着色器", TerminalPlanner.Target.APP);
        generation("做一个网页应用，用着色器逐帧翻页", TerminalPlanner.Target.APP);
        generation("独立应用里使用 WebGL 写逐帧的翻页动画", TerminalPlanner.Target.APP);
        expect(OPEN,"打开应用 桌面渲染");
        expect(PAIRING,"主屏逐帧换页 配对码 123456");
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
        for (String raw : new String[]{"script", "DESKTOP.", "{\"type\":\"APP\"}", "推荐 **APP**，适合相机。"})
            TerminalPlanner.Target.parse(raw);
        // Only a single known draft type can reach a generator. Never execute a model's answer.
        for (String raw : new String[]{null, "", "ADB", "OPEN", "执行关机", "APP\n打开微信",
                "WINDOW SCRIPT", "APP / WINDOW", "{\"type\":\"APP\",\"exec\":true}", "<html>APP</html>"}) {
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
