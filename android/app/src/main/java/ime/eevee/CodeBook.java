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
    static final int LIMIT = 48000;
    static final String[] EXAMPLES = {"prism", "gravity", "gesture", "ledger", "audio", "sidebar", "dance", "synth", "orbit", "float", "compass", "runtime", "frequency", "pulse", "petals", "halo"};
    private static final Pattern TITLE = Pattern.compile("(?is)<title\\s*>([^<]{1,150})</title\\s*>");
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
            throw new IOException("请使用非空的单文件 HTML，最多 48000 字");
        if (generated && (!html(code) || !code.toLowerCase(java.util.Locale.ROOT).endsWith("</html>")))
            throw new IOException("模型未返回完整 HTML，请简化需求后再试。原代码已保留。");
        if (!code.contains("<") || !code.contains(">")) throw new IOException("请粘贴 HTML 源码，脚本写在 <script> 标签内");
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
        List<String> result = new ArrayList<>();
        for (String id : prefs(c).getString("index", "").split(",")) {
            if (load(c, id) != null && !result.contains(id)) result.add(id);
        }
        return result;
    }

    static String load(Context c, String id) {
        if (id == null || !id.matches("[a-f0-9]{32}")) return null;
        return prefs(c).getString("html_" + id, null);
    }

    static String create(Context c, String source) throws IOException {
        String code = parse(source, false);
        List<String> ids = ids(c);
        if (ids.size() >= 32) throw new IOException("已保存 32 个程序，请先删除不需要的作品");
        String id = UUID.randomUUID().toString().replace("-", "");
        ids.add(0, id);
        prefs(c).edit().putString("index", String.join(",", ids)).putString("html_" + id, code)
                .putLong("created_" + id, System.currentTimeMillis()).apply();
        return id;
    }

    static long created(Context c, String id) { return prefs(c).getLong("created_" + id, 0); }

    static boolean favorite(Context c, String id) { return prefs(c).getBoolean("favorite_" + id, false); }

    static void favorite(Context c, String id, boolean value) {
        if (load(c, id) != null) prefs(c).edit().putBoolean("favorite_" + id, value).apply();
    }

    static String data(Context c, String id) {
        return load(c, id) == null ? "{}" : prefs(c).getString("data_" + id, "{}");
    }

    static void save(Context c, String id, String json) {
        if (load(c, id) != null && json != null && json.length() <= 16384)
            prefs(c).edit().putString("data_" + id, json).apply();
    }

    static void delete(Context c, String id) {
        List<String> ids = ids(c);
        if (!ids.remove(id)) return;
        RuntimeTasks.stop(c, id);
        ProgramApps.clear(c, id);
        if (("code:" + id).equals(MiniService.active(false))) MiniService.stop(c, false);
        prefs(c).edit().putString("index", String.join(",", ids)).remove("html_" + id).remove("data_" + id)
                .remove("created_" + id).remove("favorite_" + id).apply();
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
            主窗可用 ee.createWindow('tools',{anchor:'right',width:160,height:220}) 建立最多两个子窗，名称为字母开头的1到24位英文、数字、下划线或短横线。
            按 ee.windowId 分支渲染，子窗可各自调整大小位置。对方就绪后 ee.post('tools',data) 发送小 JSON，ee.onMessage(({from,data})=>{}) 接收，子窗启动后可主动通知主窗。Runtime 的窗口共享作品存档，旧版悬浮程序只有主窗可持久保存。
            ee.onApps(apps=>{}) 收到用户主动选中的最多4个 {id,label,icon}，icon 为 data URL，仅在图标点击回调中 ee.launch(id) 请求打开，用户确认后启动。无权直接操控系统桌面或其他应用。
            ee.onMusic(m=>{}) 收到系统输出的 level,bass,mid,treble,beat (0..1)，status 为 off/permission/silent/unavailable/live。仅 live 有信号；演示动效必须标明演示。悬浮不支持摄像头或麦克风。ee.log('信息') 写本次运行日志。
            """;

    static String prompt(Context c, String request, String source) {
        if (desktopPrompt(request, source)) return DesktopTask.prompt(c, request, source);
        boolean desktop = DesktopTask.uses(source) || request.matches("(?is).*(?:桌面|主屏|launcher|桌面图标).*");
        StringBuilder devices = new StringBuilder();
        for (Signal s : Signal.values()) {
            if (s == Signal.CAMERA || !s.supported(c)) continue;
            devices.append(s.title).append(" ").append(s.available).append(" -> ")
                    .append(String.join(", ", s.fields)).append('\n');
        }
        return """
                为手机竖屏制作可运行的中文应用，返回完整 <!doctype html><html>... </html>，不要 Markdown 和额外说明。
                只用一个文件。写简短 title、viewport、内联 style、body 和原生 JavaScript script。布局响应式，按钮易触摸。
                用真实可操作的逻辑、数据与状态，按要求自己编写 DOM、CSS、SVG 或 Canvas 2D/WebGL。不要伪造传感器读数或功能。
                这是离线隔离环境。只能通过下述运行接口使用设备或文件。没有联网、任意系统命令、外部库、弹窗、外部跳转、浏览器存储或浏览器设备权限。
                不调用 getUserMedia、DeviceMotion、geolocation、eval、alert、prompt、postMessage、import、Worker。像素图可用 data URL。
                JS 可在 script 内直接用 window.ee。ee.get('n',默认值) 同步读，ee.set('n',值) 写 JSON，合计16KiB。预览不持久化。
                用户主动在上方“设备”面板开启硬件。不要自己请求权限。无采样时提供可用触摸替代，首次回调前也要显示内容。
                ee.onSensors(s=>{...}) 获得平坦对象。先检查相应 Available 布尔字段。未开启的字段可能不存在。
                tiltX、tiltY 屏幕向右、向下为正 -1..1。shake 及音频 0..1，gyro rad/s，heading 度，lux 勒克斯。
                near、charging 布尔，battery 0..1，pressure hPa，relativeHeight 米，speedMps 米每秒。硬件列表
                """ + devices + "前摄 " + CodeCamera.available(c, true) + "，后摄 " + CodeCamera.available(c, false) + "\n" + """
                ee.onCamera(f=>{...}) 在开启时获得本地帧，停止时可能传 null。if(f) ctx.drawImage(f.image,0,0,w,h)。
                f.width、height、front、brightness(0..1)。已旋正，前置已镜像。需要识别时提示同时开启“视觉识别”。
                f.faces 为数组，每个 {x,y,width,height,eyes:[{x,y},{x,y}],nose:{x,y},mouth:{x,y}}。f.hands 为数组，每个 {gesture,points:[{x,y,z},...]}。
                识别 x/y 为左上角起点归一化 0..1，手 21 点，食指尖8，拇指尖4。gesture 可为 open/fist/pinch/point/other。
                禁止记录或外传图像、识别数据和隐私。不要求的传感器不要使用。错误要在页面内提示。尽量将源码控制在 10000 字以内。
                """ + EeveeRuntime.API + WINDOW_API + SynthBus.api("ee.sound")
                + (desktop ? "\n桌面分支用以下协议，仅在 r.host==='desktop' 时注册 ee.onDesktop，以下限制只适用于桌面。\n"
                    + DesktopTask.instructions(c, request, source) + DesktopSensors.api(c) : "")
                + "\n请以单文件 EEVEE Runtime 作品交付，必须有 eevee-runtime 标记和可独立使用的 app 界面，按需以 r.host 区分悬浮和桌面分支。"
                + "ee.sound.enabled 表示用户允许发声且合成总音量已开。需要声音时可提示用户点顶部「声音」。"
                + (source.isEmpty() ? "" : "\n根据当前源码修改，保留无关功能。返回完整修改版。\n" + source)
                + "\n用户要求\n" + request;
    }

    static boolean desktopPrompt(String request, String source) {
        return !EeveeRuntime.uses(source) && !EeveeRuntime.requested(request)
                && !(DesktopTask.uses(source) && EeveeRuntime.requested("伊布桌面，" + request))
                && (DesktopTask.uses(source) || source.isEmpty() && DesktopTask.requested(request));
    }

    private CodeBook() {}
}
