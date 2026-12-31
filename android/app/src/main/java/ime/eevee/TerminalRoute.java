package ime.eevee;

import java.io.IOException;
import java.util.regex.Pattern;

/** Local only. The composer and the submit button must agree on the destination. */
final class TerminalRoute {
    enum Kind {
        PAIRING, LONG, CAMERA_CODE, DESKTOP, MINI, GRAY, FILTER, SENSORS, ADB, OPEN,
        CREATIVE_EXAMPLE, DESIGN_EXAMPLE, TASK_EXAMPLE, IMPORT_EFFECT, IMPORT_FILTER, CODE_EDITOR, MINI_EDITOR,
        VISUAL, SCRIPT, PLAN
    }

    final Kind kind;
    final int index;
    final String label;

    private TerminalRoute(Kind kind, String label) {
        this(kind, label, -1);
    }

    private TerminalRoute(Kind kind, String label, int index) {
        this.kind = kind;
        this.label = label;
        this.index = index;
    }

    // Only read bundled documents, once. Never parse user-supplied JSON on every keystroke.
    private static final String[] MINI_TITLES = new String[MiniDesign.EXAMPLES.length];
    static {
        for (int i = 0; i < MINI_TITLES.length; i++) {
            try { MINI_TITLES[i] = MiniSpec.parse(MiniDesign.EXAMPLES[i]).title; }
            catch (IOException invalid) { MINI_TITLES[i] = null; }
        }
    }

    private static final Pattern PROGRAM = Pattern.compile("(?i)手势识别|人脸识别|体感游戏|小游戏|网页应用|"
            + "(?:独立应用|应用内|应用里|app).{0,36}(?:着色器|shader|WebGL|逐帧|物理布局)|"
            + "(?:用|调用|使用|通过|接入|跟随|结合).{0,12}(?:相机|摄像头)|"
            + "(?:相机|摄像头|手势).{0,16}(?:识别|追踪|跟踪|互动|控制|绘画|画画|游戏|拍照|像素)|"
            + "(?:做|写|开发|设计|生成|制作|创建).{0,24}(?:小程序|应用程序|app\\b|网页工具)");
    private static final Pattern AUTOMATION = Pattern.compile("自动化|提醒我|提醒喝水|喝水提醒|定时提醒|"
            + "(?:每隔|每天|每周|每晚|每小时|每分钟|定时|充电|电量|摇一摇|摇晃|分钟后|小时后).{0,36}(?:提醒|打卡|通知|自动打开)");
    private static final Pattern COMPONENT = Pattern.compile("小组件|桌面组件|悬浮组件|悬浮球|桌面挂件|"
            + "(?:悬浮|桌面).{0,12}(?:时钟|倒计时|闹钟|便利贴|便签|挂件|天气|日历|计数|看板)");
    private static final Pattern SCRIPT = Pattern.compile("(?i)脚本|python|shell|bash|标准输入|文本处理");
    private static final Pattern TEXT_WORK = Pattern.compile("(?i)词频|字频|去重|排序|统计|求和|求平均|"
            + "(?:提取|清洗|合并|拆分|格式化|转换|处理|过滤|计算).{0,18}(?:文本|数字|数值|名单|单词|行数|字数|邮箱|网址|csv|json)|"
            + "(?:文本|名单|表格|csv|json).{0,18}(?:分组|提取|清洗|合并|拆分|格式化|转换|过滤|替换)");
    private static final Pattern JSON_START = Pattern.compile("(?i)^(?:\\x60{3}(?:json)?\\s*)?\\{");
    // A word boundary before adb does not match when the previous character is Chinese.
    private static final Pattern PAIRING = Pattern.compile("(?i)adb\\s+(?:connect|pair)\\b|(?:配对|无线调试)[：:\\s]*\\d{6}\\b");
    private static final Pattern SETTINGS = Pattern.compile("(?i)^(?:请)?(?:帮我|给我|我想)?(?:把|将|让)?(?:手机|系统)?"
            + "(?:(?:打开|关闭|开启)(?:蓝牙|飞行模式|无线网络|wi-?fi)|重启手机|重启系统|关机|"
            + "(?:设置|修改|调整|更改|恢复|关闭|打开|开启)?(?:自动)?(?:息屏|熄屏|休眠|屏幕亮度|系统亮度)(?:时间|时长)?"
            + "(?:调到|改成|改为|设为|设置为|调整到|调成|调为|为)?(?:[\\d一二两三四五六七八九十半]+(?:秒|分钟|小时|%|％)?|常亮|永不)?)$");

    static boolean scriptOrAutomation(String command) {
        return SCRIPT.matcher(command).find() || AUTOMATION.matcher(command).find();
    }

    static String document(String command) {
        if (command.startsWith("```") && command.endsWith("```") && JSON_START.matcher(command).find())
            return command.substring(3, command.length() - 3).replaceFirst("(?i)^json", "").trim();
        return command;
    }

    static TerminalRoute visual() { return new TerminalRoute(Kind.VISUAL, "创作特效"); }

    static TerminalRoute pick(String input, boolean configured) {
        String command = input == null ? "" : input.trim();
        if (DeviceAction.pairingInput(command) || PAIRING.matcher(command).find())
            return new TerminalRoute(Kind.PAIRING, "配对信息");
        if (CodeBook.html(command)) return new TerminalRoute(Kind.CAMERA_CODE, "导入程序");
        if (JSON_START.matcher(command).find()) {
            if (command.contains("\"blocks\"")) return new TerminalRoute(Kind.MINI, "导入小应用");
            if (command.contains("\"strength\"") && command.contains("\"layers\""))
                return new TerminalRoute(Kind.IMPORT_FILTER, "导入滤镜");
        }
        if (command.startsWith("{") || CreativeProgram.looksLikeCode(command))
            return new TerminalRoute(Kind.IMPORT_EFFECT, "导入特效");
        if (command.length() > EngineSettings.COMMAND) return new TerminalRoute(Kind.LONG, "需求过长");
        // Very long briefs skip the collection of legacy per-feature regular expressions.
        if (command.length() > 1500) return new TerminalRoute(Kind.PLAN, "AI 判断用途");

        DeviceAction action = DeviceAction.match(command);
        if (action != null) return new TerminalRoute(Kind.ADB, action.writes ? "调整设置" : "查看设备");
        if (DeviceAction.opensBridge(command)) return new TerminalRoute(Kind.ADB, "本机 ADB");
        if (ScreenColors.matches(command)) return new TerminalRoute(Kind.GRAY, "屏幕灰度");

        String name = command.replaceFirst("[.，,、…]+$", "").replaceAll("[<>＜＞。！!？?\\s]", "")
                .replaceFirst("^(?:请)?(?:帮我|给我)?(?:打开|启动|进入|查看|体验|试试|运行|玩)(?:一下)?", "");
        boolean launch = LocalOpen.matches(command);
        if (name.matches("(?:我的桌面|伊布桌面|可编程桌面|桌面管理|管理桌面功能)"))
            return new TerminalRoute(Kind.DESKTOP, "我的桌面");
        if (launch) {
            try {
                if (LocalOpen.parse(command).folder) return new TerminalRoute(Kind.OPEN, "打开文件夹");
            } catch (IllegalArgumentException invalid) {
                // LocalOpen.handle displays the validation error without sending the path to AI.
                return new TerminalRoute(Kind.OPEN, "打开应用");
            }
            if (name.matches("(?i)(?:应用程序|应用|软件|app).+")) return new TerminalRoute(Kind.OPEN, "打开应用");
        }
        if (name.matches("(?:手机)?传感器(?:中心|列表|清单)?")) return new TerminalRoute(Kind.SENSORS, "传感器中心");
        if (name.matches("(?:伊布)?(?:朗读室|朗读器|语音合成|语音合成器|文字转语音|离线朗读)"))
            return new TerminalRoute(Kind.CAMERA_CODE,"伊布朗读室",SpeechSpec.EXAMPLE);
        if (name.equals("语音报时") || name.equals("随身播报"))
            return new TerminalRoute(Kind.CAMERA_CODE,"随身播报",SpeechSpec.CLOCK);
        if (name.equals("专注节拍") || name.equals("充电手记"))
            return new TerminalRoute(Kind.CAMERA_CODE,"自动化示例",name.equals("专注节拍")?AutomationSpec.FOCUS:AutomationSpec.POWER);
        if (name.equals("系统控制") || name.equals("系统遥控台"))
            return new TerminalRoute(Kind.CAMERA_CODE,"系统遥控台",DeviceGuide.CONTROLS);
        if ((AutomationGuide.requested(command) || DeviceGuide.controls(command)) && (!launch || SETTINGS.matcher(command).matches()))
            return new TerminalRoute(Kind.CAMERA_CODE,"EEVEE Runtime");
        // Unsupported settings only open the local device panel. No arbitrary shell command is run.
        if (SETTINGS.matcher(command).matches()) return new TerminalRoute(Kind.ADB, "设备操作");
        if (name.matches("(?i)(?:(?:AI)?自由编程|(?:EEVEE)?Runtime|伊布运行时|编辑HTML源码|源码编辑器)"))
            return new TerminalRoute(Kind.CODE_EDITOR, "编辑源码");
        if (name.matches("(?i)(?:AI)?小应用(?:创作中心|中心|编辑器)?"))
            return new TerminalRoute(Kind.MINI_EDITOR, "小应用编辑器");
        if (!launch && CodeBook.widgetRequest(command)) return new TerminalRoute(Kind.CAMERA_CODE, "交互小组件");
        if (!launch && EeveeRuntime.requested(command)) return new TerminalRoute(Kind.CAMERA_CODE, "EEVEE Runtime");
        if (FilterCenterActivity.opensPanel(command) || !launch && FilterCenterActivity.matches(command))
            return new TerminalRoute(Kind.FILTER, "全局滤镜");

        TerminalRoute example = example(name, configured);
        if (example != null) return example;

        // Launching the existing calculator/camera is quite different from creating one.
        if (launch) return new TerminalRoute(Kind.OPEN, "打开应用");

        if (DesktopTask.pageTransformRequest(command) && !DesktopTask.redesign(command))
            return new TerminalRoute(Kind.CAMERA_CODE, DesktopTask.pagerRequest(command)
                    ? "自定义桌面转场与指示器" : "自定义桌面转场");
        if (DesktopTask.pagerRequest(command) && !DesktopTask.redesign(command))
            return new TerminalRoute(Kind.CAMERA_CODE, "自定义桌面分页指示器");
        if (DesktopTask.renderingRequest(command) && !DesktopTask.redesign(command))
            return new TerminalRoute(Kind.CAMERA_CODE, "自定义桌面渲染与交互");
        if (SynthBus.arrangement(command) && !scriptOrAutomation(command))
            return new TerminalRoute(Kind.CAMERA_CODE, "音乐工作站");
        if (command.contains("粒子图层")) return visual();
        if (DesktopTask.requested(command)) return new TerminalRoute(Kind.CAMERA_CODE,
                DesktopTask.redesign(command) ? "重新设计基础场景" : "添加桌面功能");
        if (CodeBook.windowRequest(command)) return new TerminalRoute(Kind.CAMERA_CODE, "自由窗口");
        if (SynthBus.requested(command) && !scriptOrAutomation(command)) {
            if (command.matches("(?is).*(特效|粒子|烟花|雨滴|画布|水波|下雨|落雪|webgl).*"))
                return new TerminalRoute(Kind.VISUAL, "有声特效");
            return new TerminalRoute(Kind.CAMERA_CODE, "合成声音");
        }
        if (SCRIPT.matcher(command).find() && !command.contains("特效") && !command.contains("动效"))
            return new TerminalRoute(Kind.SCRIPT, "编写脚本");
        if (AUTOMATION.matcher(command).find()) return new TerminalRoute(Kind.MINI, "自动化");
        if (COMPONENT.matcher(command).find()) return new TerminalRoute(Kind.MINI, miniLabel(command));
        if (CodeBook.matches(command) || PROGRAM.matcher(command).find())
            return new TerminalRoute(Kind.CAMERA_CODE, "编写程序");
        if (command.contains("滤镜")) return new TerminalRoute(Kind.FILTER, "全局滤镜");
        if (MiniSpec.matches(command)) return new TerminalRoute(Kind.MINI, miniLabel(command));
        if (EffectDesigns.looksVisual(command)) return visual();
        if (TEXT_WORK.matcher(command).find()) return new TerminalRoute(Kind.SCRIPT, "编写脚本");
        // Unknown requests may describe experiences a text-only script cannot create.
        // Classification is deferred until the user reviews which service will receive it.
        return new TerminalRoute(Kind.PLAN, "AI 自动创作");
    }

    private static String miniLabel(String command) {
        String kind = MiniSpec.suggest(command);
        return kind.isEmpty() ? "创作小应用" : MiniSpec.kindName(kind);
    }

    private static TerminalRoute example(String name, boolean configured) {
        if (name.matches("(?i)(?:伊布|可编程)?(?:音乐工作站|音频工作站|多轨工作站|DAW)"))
            return new TerminalRoute(Kind.CAMERA_CODE, "音乐工作站", SynthBus.STUDIO);
        if (name.matches("(?:可编程|指尖)?(?:声音|音频|音效|音乐)?合成器"))
            return new TerminalRoute(Kind.CAMERA_CODE, "合成器示例", SynthBus.EXAMPLE);
        if (name.matches("(?:桌面律动|桌面图标跳舞|桌面图标律动|图标跟随音乐跳舞)")
                || (!configured && name.matches("(?:帮我)?让(?:桌面|主屏)?图标跟(?:着|随)音乐跳舞")))
            return new TerminalRoute(Kind.CAMERA_CODE, "桌面示例", DesktopTask.DANCE);
        for (int i = 0; i < CodeStudioActivity.TITLES.length; i++)
            if (name.equals(CodeStudioActivity.TITLES[i])) return new TerminalRoute(Kind.CAMERA_CODE, "示例程序", i);
        for (int i = 0; i < MINI_TITLES.length; i++)
            if (name.equals(MINI_TITLES[i])) return new TerminalRoute(Kind.MINI, "示例小应用", i);
        if (DesktopTask.requested(name) || SynthBus.requested(name)) return null;
        CreativeExample scene = CreativeExample.match(name);
        if (scene != null) return new TerminalRoute(Kind.CREATIVE_EXAMPLE, "示例特效", scene.ordinal());
        int design = EffectDesigns.match(name, !configured);
        if (design >= 0) return new TerminalRoute(Kind.DESIGN_EXAMPLE, "示例特效", design);
        int task = TaskBook.match(name);
        if (task >= 0) return new TerminalRoute(Kind.TASK_EXAMPLE, "示例任务", task);
        return null;
    }
}
