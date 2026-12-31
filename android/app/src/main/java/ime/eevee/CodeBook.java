package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.ShortcutManager;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.UUID;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Offline source documents. Each saved revision gets a separate, opaque local data namespace. */
final class CodeBook {
    private static final Pattern ID = Pattern.compile("[a-f0-9]{32}");
    static final int LIMIT = 320000, STATE_BYTES = 256 * 1024;
    static final int NATIVE_CAMERA = 20;
    static final String[] EXAMPLES = {"prism", "gravity", "gesture", "ledger", "audio", "sidebar", "dance", "synth", "orbit", "float", "compass", "runtime", "frequency", "pulse", "petals", "halo", "tidal-widget", "comet-pager", "cube-pages", "aurora-pages", "native-camera", "studio", "links", "system-controls", "auto-focus", "auto-power", "speech", "auto-voice", "glass", "city", "shatter", "tide"};
    private static final Pattern TITLE = Pattern.compile("(?is)<title\\s*>([^<]{1,150})</title\\s*>");
    private static final Pattern WIDGET = Pattern.compile("(?i)小组件|桌面组件|主屏组件|桌面微件|主屏微件|widget");
    private static final Pattern WIDGET_CODE = Pattern.compile("(?i)代码|编程|html|javascript|canvas|webgl|自绘|互动|交互|"
            + "动效|动画|特效|粒子|小游戏|悬浮窗|浮窗|侧边栏|3d|用\\s*js|逐帧|着色器|shader|AGSL|物理布局");
    private static final Pattern WIDGET_INPUT = Pattern.compile("(?i)音乐|节奏|节拍|律动|频谱|低音|音频|声波|"
            + "相机|摄像头|镜头|前摄|后摄|传感器|重力|倾斜|陀螺仪|摇晃|摇一摇|晃动|加速度|磁场|指南针|环境光|光照|距离感应|气压|"
            + "music|beat|sensor|ee\\.sound|tilt|camera|gyroscope");
    private static final Pattern OTHER_HOST = Pattern.compile("(?is)悬浮小组件|(?:系统|原生|第三方|小米)(?:桌面|主屏)?小组件|"
            + "跨应用|自动化|定时提醒|runtime|运行时|(?:小组件|微件|widget).{0,16}(?:改|变|做|转|设)[成为].{0,5}(?:悬浮|浮窗|侧边栏)");
    private static final Pattern WIDGET_TAG = Pattern.compile("(?i)<meta\\s+[^>]*?name\\s*=\\s*['\"]?eevee-widget\\b");
    private static final Pattern INTENT = Pattern.compile("(?is)(自由编程|代码模式|编程模式|自定义代码|用(?:html|js|javascript)写|"
            + "(?:做|写|开发|制作|生成|实现|设计|创建|编程).{0,48}(?:摄像头|相机|小游戏|网页应用|互动网页|手势识别|人脸识别|"
            + "账本|记账|日历|画板|图表|像素画|自由布局|音频可视化|声波|代码小应用|独立(?:小)?应用)|"
            + "(?:相机|摄像头|交互|传感器|手势|编程|陀螺仪|音频).{0,22}(?:小应用|小工具|小游戏|应用程序|小程序))");

    static boolean html(String value) {
        return value.regionMatches(true, 0, "<!doctype", 0, 9) || value.regionMatches(true, 0, "<html", 0, 5)
                || value.regionMatches(true, 0, "```html", 0, 7);
    }

    static boolean matches(String command) {
        return html(command) || command.length() <= 1500 && (INTENT.matcher(command).find()
                || EeveeRuntime.requested(command) || DesktopTask.requested(command) || windowRequest(command) || SynthBus.requested(command));
    }

    // A widget made of code lives inside the grid. Decorating an existing
    // widget's surroundings is still a launcher program; plain cards use Mini.
    static boolean widgetRequest(String command) {
        if (DeviceGuide.requested(command) || AutomationGuide.requested(command)) return false;
        if (command.length() > 2000 || !WIDGET.matcher(command).find() || OTHER_HOST.matcher(command).find()
                || DesktopTask.requested(command)) return false;
        return WIDGET_CODE.matcher(command).find() || !TerminalRoute.scriptOrAutomation(command)
                && (WIDGET_INPUT.matcher(command).find() || SpeechSpec.requested(command) || SynthBus.requested(command));
    }

    static boolean widgetPrompt(String request, String source) {
        if (DeviceGuide.requested(request)) return false;
        if (source.isEmpty()) return widgetRequest(request);
        return !EeveeRuntime.uses(source) && !DesktopTask.uses(source)
                && (WIDGET_TAG.matcher(source).find() || widgetRequest(request));
    }

    static boolean windowRequest(String command) {
        return command.matches("(?is).*(侧边栏|侧栏|侧拉栏|侧滑栏|边缘栏|抽屉栏|工具条|快捷启动器|灵动岛|"
                + "多窗口|子窗口|自由窗口|自由悬浮|悬浮窗口|可收起|可折叠|悬浮菜单|圆形菜单|悬浮面板|"
                + "(?:窗口|浮窗).{0,24}(?:移动|贴边|吸附|收起|展开|拖拽|拖动|伸缩|交互|多开)|"
                + "(?:创建|生成|做|写|画|设计).{0,18}(?:窗口|浮窗|悬浮条|悬浮栏|悬浮按钮)|"
                + "(?:节拍|律动|音乐|频谱|节奏).{0,22}(?:图标|跳舞|抖动|跳动|跳跃|律动|震动|频谱|舞动|悬浮|可视化)|"
                + "图标.{0,22}(?:跳舞|抖动|音乐|跳动|律动|舞动)).*");
    }

    static String parse(String input, boolean generated) throws IOException {
        String code = input.trim();
        if (code.startsWith("```") && code.endsWith("```") && code.indexOf('\n') > 0) {
            int first = code.indexOf('\n') + 1;
            if (first < code.length() - 3) code = code.substring(first, code.length() - 3).trim();
        }
        if (code.isEmpty() || code.length() > LIMIT || code.indexOf('\0') >= 0)
            throw new IOException("请提供有效的 HTML，项目打包后最多 320000 字符");
        if (generated && (!html(code) || !code.toLowerCase(java.util.Locale.ROOT).endsWith("</html>")))
            throw new IOException("模型未返回完整 HTML，请简化需求后再试。原代码已保留。");
        if (!code.contains("<") || !code.contains(">")) throw new IOException("请粘贴 HTML 源码，脚本写在 <script> 标签内");
        if (AutomationSpec.marked(code)) AutomationSpec.parse(code);
        return code;
    }

    static String title(String code) {
        Matcher match = TITLE.matcher(code);
        if (!match.find()) return "我的程序";
        String result = match.group(1).replaceAll("[\\p{Cc}\\p{Cf}]", "").trim();
        if (result.isEmpty()) return "我的程序";
        return result.substring(0, result.offsetByCodePoints(0, Math.min(20, result.codePointCount(0, result.length()))));
    }

    static String example(Context c, String name) throws IOException {
        if (!java.util.Arrays.asList(EXAMPLES).contains(name)) throw new IOException("示例不可用");
        try (InputStream in = c.getAssets().open("code/examples/" + name + ".html")) {
            ByteArrayOutputStream bytes = new ByteArrayOutputStream();
            byte[] block = new byte[8192];
            for (int n; (n = in.read(block)) != -1;) bytes.write(block, 0, n);
            return parse(new String(bytes.toByteArray(), StandardCharsets.UTF_8), false);
        }
    }

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("code_works_v1", Context.MODE_PRIVATE);
    }

    static List<String> ids(Context c) {
        java.util.Set<String> result = new java.util.LinkedHashSet<>();
        for (String id : prefs(c).getString("index", "").split(",")) {
            if (load(c, id) != null) result.add(id);
        }
        return new ArrayList<>(result);
    }

    static String load(Context c, String id) {
        if (id == null || !ID.matcher(id).matches()) return null;
        return prefs(c).getString("html_" + id, null);
    }

    static String create(Context c, String source) throws IOException {
        return create(c,source,null);
    }

    // A series is an index only. Code, work data, grants and runtime registrations never share IDs.
    static synchronized String create(Context c,String source,String parent) throws IOException {
        String code = parse(source, false);
        List<String> ids = ids(c);
        if (ids.size() >= 128) throw new IOException("已保存 128 个程序，请先删除不需要的作品");
        String id = UUID.randomUUID().toString().replace("-", "");
        SharedPreferences p=prefs(c);
        SharedPreferences.Editor editor=p.edit();
        if (parent!=null && ids.contains(parent)) {
            String root=p.getString("series_"+parent,parent);
            int number=1;
            for (String other:ids) if (root.equals(p.getString("series_"+other,other)))
                number=Math.max(number,version(c,other));
            editor.putString("series_"+id,root).putInt("version_"+id,number+1);
        }
        ids.add(0, id);
        editor.putString("index", String.join(",", ids)).putString("html_" + id, code)
                .putLong("created_" + id, System.currentTimeMillis()).apply();
        return id;
    }

    static int version(Context c,String id) { return prefs(c).getInt("version_"+id,1); }

    static List<String> versions(Context c,String id) {
        if (load(c,id)==null) return Collections.emptyList();
        SharedPreferences p=prefs(c);
        String root=p.getString("series_"+id,id);
        List<String> result=new ArrayList<>();
        for (String other:ids(c)) if (root.equals(p.getString("series_"+other,other))) result.add(other);
        return result;
    }

    static synchronized String restore(Context c,String current,String older) throws IOException {
        if (!versions(c,current).contains(older)) throw new IOException("版本不在当前作品的记录中");
        return create(c,load(c,older),current);
    }

    static long created(Context c, String id) { return prefs(c).getLong("created_" + id, 0); }

    static boolean favorite(Context c, String id) { return prefs(c).getBoolean("favorite_" + id, false); }

    static void favorite(Context c, String id, boolean value) {
        if (load(c, id) != null) prefs(c).edit().putBoolean("favorite_" + id, value).apply();
    }

    // The OS rewrites the whole preferences file on every commit. Never rewrite the code
    // library or other works for an individual score, drag position or timer update.
    private static SharedPreferences states(Context c, String id) {
        return c.getSharedPreferences("code_state_" + id, Context.MODE_PRIVATE);
    }

    static String data(Context c, String id) {
        if (load(c,id) == null) return "{}";
        String current = states(c,id).getString("data",null);
        return current != null ? current : prefs(c).getString("data_" + id, "{}");
    }

    static boolean validState(String json) {
        return json != null && (json.length() <= STATE_BYTES / 3 ||
                json.length() <= STATE_BYTES && json.getBytes(StandardCharsets.UTF_8).length <= STATE_BYTES);
    }

    static void save(Context c, String id, String json) {
        if (load(c,id) == null || !validState(json)) return;
        SharedPreferences state = states(c,id);
        if (!json.equals(state.getString("data",null))) state.edit().putString("data",json).apply();
    }

    static synchronized void delete(Context c, String id) {
        List<String> ids = ids(c);
        if (!ids.remove(id)) return;
        RuntimeTasks.stop(c, id);
        AutomationService.forget(c,id);
        ProgramApps.clear(c, id);
        SceneGrant.delete(c,id);
        SystemGrants.delete(c,id);
        WorkTiles.delete(c,id);
        CodeDeviceMemory.clear(c, id);
        if (("code:" + id).equals(MiniService.active(false))) MiniService.stop(c, false);
        prefs(c).edit().putString("index", String.join(",", ids)).remove("html_" + id).remove("data_" + id)
                .remove("created_" + id).remove("favorite_" + id)
                .remove("series_"+id).remove("version_"+id).apply();
        states(c,id).edit().clear().apply();
        StudioMedia.deleteWork(c, id);
        try {
            c.getSystemService(ShortcutManager.class).disableShortcuts(Collections.singletonList("code_" + id), "程序已删除");
        } catch (RuntimeException ignored) { /* Opening an obsolete shortcut also checks the id. */ }
    }

    static String floatingSource(Context c, String session) {
        return session != null && session.startsWith("code:") ? load(c, session.substring(5)) : null;
    }

    static final String WINDOW_API = """
            制作悬浮程序时使用下面的运行接口，不套用任何预制卡片。在 HTML 的 head 里写 <meta name="eevee-window">。
            应用内 ee.floating=false，先在页面内画出可操作的模拟窗口和背景。用户保存后点「悬浮运行」才会上桌面。
            真实悬浮时 ee.floating=true，每个窗口独立运行同一份 HTML，body 的 margin:0，背景透明，铺满视口。
            ee.windowId 是 main 或子窗名称。主窗口启动时调用 ee.window({anchor:'left',width:32,height:128,x:0,y:0,radius:14})。
            尺寸单位 dp，锚点为 left/right/center/top/bottom/top-left/top-right/bottom-left/bottom-right，左右锚点垂直居中。
            x 正向右，y 正向下，相对锚点偏移。只传需更新的字段。每边最小20，每窗占可用屏幕面积最多54%，超出自动适配。
            用 Pointer Events、touch-action:none 和 CSS 动画实现拖动、点按和手势。收起要同步缩小真实窗口，不能只隐藏内容。
            ee.onWindow(b=>{}) 收到 left,top,width,height,screenWidth,screenHeight,radius。ee.closeWindow() 关闭当前，关闭主窗结束整个任务。
            主窗可用 ee.createWindow('tools',{anchor:'right',width:160,height:220}) 建立最多五个子窗，名称为字母开头的1到24位英文、数字、下划线或短横线。
            按 ee.windowId 分支渲染，子窗可各自调整大小位置。对方就绪后 ee.post('tools',data) 发送小 JSON，ee.onMessage(({from,data})=>{}) 接收，子窗启动后可主动通知主窗。Runtime 的窗口共享作品存档，旧版悬浮程序只有主窗可持久保存。
            ee.onApps(apps=>{}) 收到用户主动选中的最多16个 {id,label,icon}，icon 为 data URL，仅在图标点击回调中 ee.launch(id) 请求打开，用户确认后启动。无权直接操控系统桌面或其他应用。
            ee.onMusic(m=>{}) 收到系统输出的 level,bass,mid,treble,beat (0..1)，status 为 off/permission/silent/unavailable/live。仅 live 有信号；演示动效必须标明演示。悬浮不支持摄像头或麦克风。ee.log('信息') 写本次运行日志。
            """;

    private static String widgetInputs(Context c) {
        StringBuilder supported = new StringBuilder();
        for (Signal s : DesktopSensors.inputs(c, -1)) {
            supported.append(s.title).append(" ").append(s.available).append(" → ")
                    .append(String.join(", ", s.fields)).append('\n');
        }
        return """
                仅按需使用 window.ee 的下列接口，可自由组合。ee.widget 为 true 时运行在伊布桌面格子里。
                设备和声音默认关闭。仅用户在「长按组件 → 更多 → 互动设置」中开启，代码不能自行授权或启动设备。
                不绘制假权限按钮。首次回调前、未授权、硬件不支持或中途停用时仍须画出完整内容，提供触摸交互，不能假装有真实数据。
                ee.onMusic(m=>{...}) 接收手机播放的音乐节拍与能量。m.status 为 live 才是真实播放，demo 必须标明演示。
                m.level、m.beat、m.bass、m.mid、m.treble 在 0..1 之间。按帧间时间平滑起落，节拍峰值只触发一次。
                off、silent、permission、unavailable 时将强度归零，回到待机。不要用麦克风、定时器或随机数冒充音乐节拍。
                ee.onSensors(s=>{...}) 接收平坦快照。只读取对应 Available 为 true 的字段，否则清除旧值。
                例如 s.tiltAvailable 时读取 s.tiltX 和 s.tiltY，向右、向下为正，范围 -1..1。轻微滤波消除抖动。
                shake 和 battery 为 0..1，gyro 单位 rad/s，heading 为度，lux 为勒克斯，pressure 为 hPa，relativeHeight 为米，near 和 charging 为布尔值。
                本机可选传感器字段
                """ + (supported.length() == 0 ? "无\n" : supported.toString())
                + "前摄 " + CodeCamera.available(c, true) + "，后摄 " + CodeCamera.available(c, false) + "\n" + """
                ee.onCamera(f=>{...}) 仅在 ee.windowId==='main' 且用户开启并选择镜头后接收本地帧。f 为 null 时立即清空旧画面和引用。
                f.image 可用 ctx.drawImage 绘制，尺寸 f.width、f.height，f.front 表示前置，f.brightness 为 0..1。
                画面已旋正、前置已镜像，按比例裁切。禁止保存、导出或传递画面和隐私数据。无手势或人脸识别、麦克风、定位。
                需要合成声音时使用 ee.sound.enabled 判断开关，关闭时保留视觉反馈。仅在触摸或明确的动作发生时以低音量触发短音，避免循环回授。
                ee.sound.play({id:'tap',wave:'sine',freq:440,endFreq:320,duration:.18,gain:.12,pan:0})。时长单位秒，0.01..8。
                wave 可选 sine/triangle/square/saw/noise。频率 20..20000 Hz，gain 0..1，pan -1..1。同 id 重触发，ee.sound.set('tap',{freq:300}) 更新，ee.sound.stop('tap') 停止。不要逐帧发声。
                """;
    }

    static final String STUDIO_MEDIA = """
            音频工作站主窗口用 ee.sound.onStudio(v=>{}) 显示状态，v.samples 为 {id,name,seconds} 数组。采样乐器 {wave:'sample',sample:'s1',root:60}，槽 s1..s8。offset、clipEnd 可指定采样原音截取起止秒数，clipEnd=0 直到末尾。
            仅应用主窗口且用户真实点击时调用 ee.sound.studio('record','s1') 或 'import'、'delete'，先保存作品。宿主确认才录音或选取音频，代码不能拿原文件和录音数据。
            导出按钮的点击中先 ee.sound.score(完整当前编曲) 再 ee.sound.studio('export')。原生导出一遍立体声 WAV，不能录制其他应用。存档只写旋律参数、推子和采样槽，重启据此还原。
            """;

    static String prompt(Context c, String request, String source) {
        return prompt(c,request,source,false);
    }

    // Project prompts provide their own editable file selection and delivery protocol.
    static String projectGuide(Context c,String request,String source) {
        return prompt(c,request,source,true).replace("只用一个文件。","")
                .replace("返回完整单文件", "项目入口为").replace("单文件最多", "整个项目最多")
                .replace("请以单文件 EEVEE Runtime 作品交付", "请以 EEVEE Runtime 作品交付");
    }

    private static String prompt(Context c, String request, String source,boolean selective) {
        if (widgetPrompt(request, source)) return """
                为伊布桌面编写一个能直接操作的小组件。返回完整单文件 <!doctype html><html>...</html>，不加 Markdown 或额外说明。
                head 中放简短中文 title、viewport 和 <meta name="eevee-widget" content="1">。内联 CSS 和原生 JavaScript。
                同一作品在应用预览和桌面格子中都要立即可用。只画组件内容，不画假桌面、标题栏、拖拽框或说明页。
                html、body 占满视口，margin:0，overflow:hidden。用容器尺寸排版，窄小到 1×1 格也保留主要读数或核心交互。
                用 ResizeObserver 响应缩放，Canvas 按实际尺寸重绘，像素比使用 devicePixelRatio。动画用 requestAnimationFrame 和帧间时间差。
                限制粒子数量，缓存渐变和背景，避免每帧分配对象。静止或不可见时停止重绘，恢复时重置上一帧时间。
                点按在 pointerup 生效，处理 pointercancel 取消本次操作。长按、组件移动、翻页和边框缩放由桌面负责。
                用 ee.get('key',默认值) 同步读取本地状态，数据变动时用 ee.set('key',值) 保存 JSON，合计不超过 256 KiB。
                翻页后组件可能重新加载，请恢复进度。预览不持久化。用真实本地逻辑，按需求编写完整功能，避免重复代码，单文件最多 320000 字符。
                这是离线隔离环境。不要创建系统悬浮窗、改变桌面图标或注册桌面帧函数。
                不联网、不外跳，不用外部库、浏览器存储、弹窗、eval、postMessage、getUserMedia、DeviceMotion、Web Audio 或浏览器设备权限。
                """ + widgetInputs(c) + SpeechSpec.api(request,source) + (SynthBus.arrangement(request) ? SynthBus.studioApi("ee.sound") : "")
                + (selective ? "" : (source.isEmpty() ? "" : "\n修改以下源码，保留无关功能，返回完整文件。\n" + source)
                + "\n用户要求\n" + request);
        if (desktopPrompt(request, source)) return selective ? DesktopTask.projectGuide(c,request,source)
                : DesktopTask.prompt(c, request, source);
        boolean desktop = DesktopTask.uses(source)
                || source.isEmpty() && (DesktopTask.pagerRequest(request) || DesktopTask.pageTransformRequest(request)
                        || DesktopTask.renderingRequest(request))
                || request.matches("(?is).*(?:桌面|主屏|launcher|桌面图标).*");
        String needs = (request + "\n" + source).toLowerCase(java.util.Locale.ROOT);
        boolean camera = !selective || needs.matches("(?s).*(?:相机|摄像|拍照|摄影|拍摄|人脸|识别|手势|镜头|取景|存图|绘画|画板|图像|camera|photo|vision).*");
        boolean sound = !selective || SynthBus.requested(request) || SynthBus.uses(source)
                || needs.matches("(?s).*(?:游戏|钢琴|乐器|节拍|录音|声音|音频|音乐|sound|music|audio).*");
        boolean window = !selective || windowRequest(request) || needs.matches("(?s).*(?:悬浮|浮窗|侧栏|侧边栏|窗口|createwindow|\\.window).*");
        boolean device = !selective || DeviceGuide.requested(request) || EeveeRuntime.requested(request)
                || needs.matches("(?s).*(?:电量|系统|设备|连接|充电|传感|蓝牙|通知|播放|震动|振动|媒体|\\.call\\(|\\.system).*");
        StringBuilder devices = new StringBuilder();
        for (Signal s : Signal.values()) {
            if (s == Signal.CAMERA || !s.supported(c)) continue;
            devices.append(s.title).append(" ").append(s.available).append(" -> ")
                    .append(String.join(", ", s.fields)).append('\n');
        }
        return """
                为手机制作可运行的中文应用，适配横竖屏和窗口尺寸变化，返回完整 <!doctype html><html>... </html>，不要 Markdown 和额外说明。
                只用一个文件。写简短 title、viewport、内联 style、body 和原生 JavaScript script。布局响应式，按钮易触摸。
                用真实可操作的逻辑、数据与状态，按要求自己编写 DOM、CSS、SVG 或 Canvas 2D/WebGL。不要伪造传感器读数或功能。
                这是离线隔离环境。只能通过下述运行接口使用设备或文件。没有联网、任意系统命令、外部库、弹窗、外部跳转、浏览器存储或浏览器设备权限。
                不调用 getUserMedia、DeviceMotion、geolocation、eval、alert、prompt、postMessage、import、Worker。像素图可用 data URL。
                JS 可在 script 内直接用 window.ee。ee.get('n',默认值) 同步读，ee.set('n',值) 写 JSON，合计256KiB。预览不持久化。
                用户主动在上方“设备”面板开启硬件。不要自己请求权限。无采样时提供可用触摸替代，首次回调前也要显示内容。
                ee.onSensors(s=>{...}) 获得平坦对象。先检查相应 Available 布尔字段。未开启的字段可能不存在。
                tiltX、tiltY 屏幕向右、向下为正 -1..1。shake 及音频 0..1，gyro rad/s，heading 度，lux 勒克斯。
                near、charging 布尔，battery 0..1，pressure hPa，relativeHeight 米，speedMps 米每秒。硬件列表
                """ + devices + "前摄 " + CodeCamera.available(c, true) + "，后摄 " + CodeCamera.available(c, false) + "\n" + (camera ? """
                ee.onCamera(f=>{...}) 在开启时获得本地帧，停止时可能传 null。if(f) ctx.drawImage(f.image,0,0,w,h)。
                f.width、height、front、brightness(0..1)。已旋正，前置已镜像。需要识别时提示同时开启“视觉识别”。
                f.faces 为数组，每个 {x,y,width,height,eyes:[{x,y},{x,y}],nose:{x,y},mouth:{x,y}}。f.hands 为数组，每个 {gesture,points:[{x,y,z},...]}。
                识别 x/y 为左上角起点归一化 0..1，手 21 点，食指尖8，拇指尖4。gesture 可为 open/fist/pinch/point/other。
                应用主窗口拍摄用原生 ee.camera，第三方浏览器权限不可用。ee.camera.preview 返回 false 表示该环境不支持拍摄，不显示快门。
                启动时在用户开设备之前调用 ee.camera.preview(取景框DOM,{fps:60})，可指定镜头支持的 size:'1920x1080'。底层等比居中 contain，html、body、取景元素及其所有祖先背景必须透明，只给控件区上色。不在上方重画预览帧。无需像素或识别时不要订阅 ee.onCamera。
                ee.camera.onChange(s=>{}) 收到 event=ready/saved/error/off，s.message、front、native、width、height(已旋正)、fpsMax、recording、videoSize、videoFps、photoSize。仅 ready 有 s.caps，保存作参考，重新 ready 时更新控件。caps.jpeg/raw/video/preview 是设备报告的宽x高字符串数组，maxJpeg/maxRaw标注需切换全像素模式的尺寸，fpsRanges是[min,max]数组，并非任意组合都能使用。不可伪称实测帧率或8K。
                像素相机、滤镜、画板等在主窗口（能力 canvasOutput）用 ee.camera.output(canvas) 注册最终画布一次，用户通过宿主「存效果图」保存当前 PNG（最多 8388608 像素、6 MiB）。不要伪造保存按钮、下载链接或成功提示。原生取景层、CSS、DOM 不在画布内。
                直接在真实点击中调用 ee.camera.photo({format:'jpeg'}) 默认最大，或传 format:'raw',size:'宽x高' 保存DNG。ee.camera.record({size:'宽x高',fps:30}) 启动MP4，默认无声，仅用户在设备勾选收音后 s.audio=true，ee.camera.stop()停止录像。只由宿主保存，等待 saved 或 error，不从预览截图。未授权提示点顶部设备。
                按 caps 支持调用 ee.camera.set({zoom:1,ev:0}) 部分更新。zoom、ev、iso、exposureNs、focusDistance 分别有 [min,max]；iso 与 exposureNs 成对，设0恢复自动；focusDistance 为屈光度，负值恢复AF。点按对焦传图像内归一化focusX和focusY。wb、effect可选值见同名数组，torch仅真实点击，stabilization、aeLock、awbLock布尔，reset:true复位。matrix 为仅取景使用的4×5颜色矩阵20数值，照片优先使用硬件effect。
                除上述用户主动拍摄外，禁止记录或外传图像、识别数据和隐私。不要求的传感器不要使用。错误要在页面内提示。按需求编写完整功能，避免重复代码，单文件最多 320000 字符。
                """ : "请勿采集或上传私人数据。仅在用户授权时使用设备。\n")
                + EeveeRuntime.API + (device ? DeviceGuide.api(c,request,source) : "")
                + AutomationGuide.api(request,source) + SpeechSpec.api(request,source)
                + (window ? WINDOW_API : "") + (sound ? SynthBus.api("ee.sound") + STUDIO_MEDIA : "")
                + (desktop ? "\n桌面分支用以下协议，仅在 r.host==='desktop' 时注册 ee.onDesktop，以下限制只适用于桌面。\n"
                    + DesktopTask.instructions(c, request, source) + DesktopSensors.api(c) : "")
                + "\n请以单文件 EEVEE Runtime 作品交付，必须有 eevee-runtime 标记和可独立使用的 app 界面，按需以 r.host 区分悬浮和桌面分支。"
                + "ee.sound.enabled 表示用户允许发声且合成总音量已开。需要声音时可提示用户点顶部「声音」。"
                + (selective ? "" : (source.isEmpty() ? "" : "\n根据当前源码修改，保留无关功能。返回完整修改版。\n" + source)
                + "\n用户要求\n" + request);
    }

    static boolean desktopPrompt(String request, String source) {
        return !(source.isEmpty() && SynthBus.arrangement(request)) && !EeveeRuntime.uses(source) && !EeveeRuntime.requested(request)
                && !(DesktopTask.uses(source) && EeveeRuntime.requested("伊布桌面，" + request))
                && (DesktopTask.uses(source) || source.isEmpty() && DesktopTask.requested(request));
    }

    private CodeBook() {}
}
