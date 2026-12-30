package ime.eevee;

import android.app.Activity;
import android.app.role.RoleManager;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.ResolveInfo;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;

import java.io.IOException;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.regex.Pattern;

/** A saved HOME scene or feature. No script or grant is accepted from a HOME intent. */
final class DesktopTask {
    static final int MAX_LAYERS = 3;
    static final int DANCE = 6, ORBIT = 8, FLOAT = 9, COMPASS = 10, PULSE = 13, PETALS = 14, HALO = 15;
    static final String DEMO = "demo", LIVE = "live", OFF = "off";
    private static final Pattern TAG = Pattern.compile("(?i)<meta\\s+[^>]*?name\\s*=\\s*['\"]?eevee-desktop\\b");
    private static final Pattern HANDLER = Pattern.compile("\\bee\\s*\\.\\s*onDesktop\\s*\\(");
    private static final Pattern BASE = Pattern.compile("(?i)(<meta\\s+[^>]*?name\\s*=\\s*['\"]?)eevee-base\\b");
    private static final Set<Runnable> listeners = new LinkedHashSet<>();
    final String id, source, mode, issue;
    final boolean paused, tilt, layer;

    // Keep the original keys for the base so upgrades need no migration or data reset.
    private static String prefix(String id, boolean layer) {
        return layer ? "layer." + id + "." : "";
    }

    private DesktopTask(String id, String code, SharedPreferences prefs, boolean layer) {
        this.id = id;
        this.layer = layer;
        source = code;
        String key = prefix(id, layer);
        mode = prefs.getString(key + "mode", OFF);
        paused = prefs.getBoolean(key + "paused", false);
        tilt = prefs.getBoolean(key + "tilt", false);
        issue = prefs.getString(key + "issue", "");
    }

    static boolean uses(String code) {
        return code != null && (TAG.matcher(code).find() || HANDLER.matcher(code).find());
    }

    // A preview never writes the active list. Editing an installed feature keeps its position.
    DesktopTask(String id, String source, String mode, boolean tilt, boolean layer) {
        this.id = id;
        this.source = source;
        this.mode = mode;
        this.tilt = tilt;
        this.layer = layer;
        paused = false;
        issue = "";
    }

    static List<DesktopTask> compose(List<DesktopTask> installed, DesktopTask draft, String replaceId) {
        List<DesktopTask> visible = new ArrayList<>();
        if (draft != null && !draft.layer) visible.add(draft);
        for (DesktopTask t : installed) {
            if (draft != null && (t.id.equals(draft.id) || t.id.equals(replaceId))) {
                if (draft.layer) visible.add(draft);
            } else if (!t.paused && (draft == null || draft.layer || t.layer)) visible.add(t);
        }
        if (draft != null && !visible.contains(draft)) visible.add(draft);
        return visible;
    }

    static boolean redesign(String request) {
        return request.length() <= 1800 && request.matches("(?is).*(?:重新设计|重做|重新创建|重建|替换|重绘|全新设计|新建|创建全新)"
                + "(?:一个|一套|我的|当前|整个|整套|全部|完整|全新|伊布|的|基础|手机|\\s){0,9}(?:桌面|主屏|基础场景|launcher)(?!上的|图标|菜单|功能|手势|小组件|组件|长按|快捷方式).*")
                && !request.matches("(?s).*(?:不要|不想|不用|无需|别|不必|避免).{0,4}(?:重新设计|重做|重新创建|重建|替换|重绘|新建).*");
    }

    static boolean baseSource(String code) {
        return code != null && BASE.matcher(code).find();
    }

    static boolean defaultLayer(Context c, String code) {
        if (baseSource(code)) return false;
        // Bundled full-screen scenes predate metadata. Preserve their exact source and grants.
        String title = CodeBook.title(code);
        for (int i : new int[]{COMPASS, ORBIT, FLOAT, EeveeRuntime.EXAMPLE}) {
            if (CodeStudioActivity.TITLES[i].equals(title)) try {
                if (code.equals(CodeBook.example(c, CodeBook.EXAMPLES[i]))) return false;
            } catch (IOException ignored) { /* Imported works default to additive. */ }
        }
        return true;
    }

    static boolean requested(String input) {
        if (redesign(input)) return true;
        if (input.length() <= 1800 && input.startsWith("伊布桌面，")) return true;
        // Distinguish extending a control already on HOME from creating a standalone widget.
        if (input.length() <= 1500 && !input.matches("(?s).*(侧边栏|侧栏|悬浮|浮窗).*")
                && input.matches("(?s).*(?:桌面|主屏).{0,12}(?:搜索框|搜索栏|搜索条|"
                        + "(?:小组件|组件|微件).{0,10}(?:周围|四周|边缘|旁边|外圈|外围|上方|下方|边框|位置键)).*")) return true;
        if (input.length() <= 1500 && input.matches("(?s).*(桌面|主屏|图标|应用图标).*")
                && input.matches("(?s).*(长按|双击|双指|捏合|多指|手势|环形菜单|滑动翻页).*")
                && !input.matches("(?s).*(侧边栏|侧栏|小组件|桌面组件).*")) return true;
        if (input.length() > 1500 || input.matches("(?s).*(侧边栏|侧栏|悬浮|浮窗|小组件|桌面组件|快捷方式).*")) return false;
        if (input.matches("(?s).*(?:给|在|往|为|到|让)?(?:当前|现有|我的|这个)?(?:桌面|主屏)(?:上|里|中|空白处)?"
                + "(?:再|也|能|可以|能不能|帮我)?(?:加|添加|叠加|新增|飘|下雨|下雪|出现|显示|生成|落下|开花|画|做|放|吹).*")
                || input.matches("(?s).*(?:长按空白处|空白处长按|长按.*环形菜单|叠加到桌面|桌面功能).*")) return true;
        return input.matches("(?is).*(伊布桌面|可编程桌面|桌面程序|launcher|桌面图标|主屏图标|"
                + "(?:桌面|主屏).{0,22}(?:变成|改成|做成|重绘|物理|三维|3d|星系|星球|引力|立体|粒子化|webgl|渲染|多指|海底|水族箱|海洋|水下)|"
                + "(?:3d|三维|重绘|物理|水族箱|海底|海洋|水下|星球|星系|立体|webgl|沉浸式|可交互).{0,14}(?:桌面|主屏)|"
                + "(?:桌面|主屏).{0,18}(?:图标|应用排列|翻页|手势)|图标.{0,22}(?:桌面|主屏|音乐|跳舞|舞动|跳动|律动|抖动|重力|摇晃|弹跳)|"
                + "(?:节拍|律动|音乐|重力|倾斜|滑动|触摸).{0,18}图标).*");
    }

    static final String API = """
            伊布桌面程序。输出完整单文件 <!doctype html><html><head><meta name="eevee-desktop"><title>标题</title></head>...
            自主实现所需画面、物理和交互。内联 CSS 与 JS，铺满视口，body margin:0。可用 Canvas 2D、SVG 或 WebGL。
            3D 可编写自己的着色器与透视投影，限制分辨率，WebGL 不可用时用单独 Canvas 降级。不要外链或导入库。
            注册同步帧函数，示例：ee.onDesktop(f=>{const scene=f.icons.map(a=>[a.x,a.y,0,1,0,0,0,1]);return {scene};});
            scene 每个图标按原顺序返回 [中心x,中心y,Z旋转角,缩放,X倾角,Y倾角,深度,不透明度]。前四项必需，后四项可省略。
            屏幕绝对坐标 dp，角度为度。可整圈旋转，缩放 0.35..2.5，倾角 ±80，深度 ±2000 越大越靠前，不透明度 0.35..1。
            f.area={x,y,w,h} 是图标/手势区域，中心留出缩放后半个图标的边距，避免遮挡。尺寸、页码或 f.revision 变化时重建布局。
            immersive:true 自绘时钟与顶部内容。保持此选项稳定，首次开启或由预览切换到主屏时区域会变化。labels:false 隐藏原生图标名称。
            f.touches 是当前按下的触点 [{id,x,y}]，用它实现任意多指组合。f.gesture 是单次事件或 null，{type,index,x,y,dx,dy,fingers,scale,rotation}，非图标 index=-1。基础事件 down/move/up/cancel/tap/hold/empty/page。
            每帧按需返回 {scene,controls:{hold:true,doubleTap:true,swipe:false,multi:true,overlay:!!menu},action}，所有选项默认 false。双指静止 1.2 秒永远暂停并打开原生管理。interact:true 接管单击图标，默认会打开应用。
            hold:true 接管长按图标与空白，doubleTap:true 启用 doubleTap 并延迟单击。swipe:true 或 capture:true 接管单指滑动，松手收到 swipe，dx/dy 为累计 dp。否则原生跟手翻页，f.paging 和 f.pageOffset 为翻页状态与横移 dp，图标坐标已补偿，无需手动偏移。
            multi:true 接管双指滑动，收到 pinch 或 rotate（含中心 x,y、相对起始 scale、rotation 角度、dx,dy）及同向 swipe。默认双指横滑翻页、上滑打开所有应用。
            自由编写菜单的绘制、动画和命中检测。长按时记住 g.index、x、y，菜单中心限制在 f.area 内。菜单展开期间每帧返回 controls.overlay:true，原生图标临时隐藏，点选收到 empty，按坐标命中，忽略长按后的 up，back/cancel/page 或点击外部关闭菜单。
            action 默认空字符串。仅在 hold、doubleTap、empty、接管的 tap 或 swipe 事件当前帧返回一次，点选时同步关闭菜单。可用 chat、terminal、drawer、manage、home（首页）、next、previous。app 打开所按图标的真实应用菜单及快捷方式，open 经用户确认后打开该图标，仅能使用真实按下的目标或该次长按打开菜单时的目标，不能指定包名或索引。
            默认真图标由原生绘制。需要自绘图标时，用户在管理中授权后 f.art 才是与 f.icons 对齐的 [{image,label}]，image 可供 drawImage 或 WebGL 纹理使用。
            仅在 f.art 非空且已完整绘制时返回 painted:true，并保持 scene 和画面中心、层次吻合。f.art 为空必须回退原生图标。不可直接启动应用。
            可自行写物理，或在帧外 const sim=ee.physics()，帧内 sim.step(f.dt,balls,f.area,{gx,gy,bounce,drag,spring}) 固定步进原地更新圆球数组。
            球为 {x,y,r,vx,vy,mass,homeX,homeY}，前三项必填，后两项弹簧锚点，dp 和秒为单位。gx/gy 加速度，bounce 0..1，drag 阻尼，spring 刚度。
            step 返回最强碰撞 {i,j,speed} 或 null，j=-1 表示墙。sim.drag(index,x,y) 每帧跟手，sim.release() 松开抛出。
            f.time、f.dt 单位秒，width,height 为全屏 dp 即 CSS 像素，columns,rows,page,pages 表示网格和页码。
            f.icons 是当前页 [{x,y,w,h,row,col}]，坐标为原始单元中心，行列和页从0起。翻页会变化，等图标载入时可为空。
            f.inherited 为真时使用用户继承的桌面。f.icons 跳过空位，含 dock、folder 布尔值和 slot 位置键（p1r2c3 表示第1页第2行第3列，d2 表示固定底栏第2位，键从1起）。底栏容量 f.dockCount。不要用数组序号猜位置，不要平移底栏翻页。
            为某个位置添加功能用 a.slot 精确匹配并保留其它图标原位。除非用户要求，不改已有布局、菜单、手势和壁纸，不主动接管输入。
            f.searchBar 为原生搜索框矩形或 null，f.widgets 为本页原生小组件矩形数组。矩形 {slot,x,y,w,h} 以左上角定位，单位 dp。组件 slot 是左上格位置键，随页横移时 x 加 f.pageOffset。搜索框固定，slot 为 search。
            可在矩形周围绘制联动效果，不遮挡图标和组件。无法读取小组件内容、搜索词、通知或操作其他应用。搜索框长按可用 controls:{searchHold:true} 接收 f.gesture.type==='searchHold'，此时可返回 action:'chat'、'search'、'terminal' 或 'shortcuts'。未要求接管则保留原操作。
            只对指定图标定义长按或双击时，使用 controls:{hold:true,holdSlot:'p1r2c3'} 或 controls:{doubleTap:true,doubleTapSlot:'d2'}，使用用户给的位置键。这样其它图标及空白处仍保留原有操作。
            f.tiltX、f.tiltY 为 -1..1，右、下为正，用户在主屏设置开启重力后生效。音乐 f.music 包含 level,bass,mid,treble,beat 0..1，
            以及 status=demo/live/silent/off/unavailable/permission。只有 demo 和 live 有节拍。不要伪造音乐数据。
            原生会管理节奏、权限与暂停。不要用定时器或 requestAnimationFrame 代替 onDesktop。
            按 f.dt 推进动画。只变换图标直接返回 scene，无需画布。全屏画布用 CSS 铺满，按 f.width、f.height 和 f.pixelRatio 设置像素尺寸，仅尺寸变化时重设并更新坐标变换。
            复用粒子、DOM、纹理和静态背景，限制对象数量。避免逐帧重建资源、全屏模糊、读取像素或写存档。
            纯图标变换返回 {scene,visual:false} 跳过透明图层合成。只有等待手势的静态功能可加 idle:true（休眠，每半秒或手势到来时唤醒）；动画或联动时省略 idle，菜单显示时省略 visual。
            可用 ee.get 和 ee.set 保存少量 JSON。无 DOM 点击、网络、包名、窗口、相机或命令权限。使用 f.gesture 和 f.touches 实现自绘交互。
            旧接口返回数组 [dx,dy,rotation,scale] 的列表或 {layout:绝对坐标列表}，新作品优先使用 {scene}。
            """;

    private static boolean adding(Context c, String command, String source) {
        if (uses(source)) for (DesktopTask t : all(c)) if (source.equals(t.source)) return t.layer;
        return !redesign(command) && (source.isEmpty() || defaultLayer(c, source));
    }

    static String generated(Context c, String command, String source, String html) throws IOException {
        if (!HANDLER.matcher(html).find()) throw new IOException("模型未注册 ee.onDesktop，请重试。原作品已保留。");
        // The model cannot promote an additive request to a replacement by changing the meta tag.
        if (adding(c, command, source)) return CodeBook.parse(BASE.matcher(html).replaceAll("$1eevee-layer"), true);
        if (baseSource(html)) return html;
        java.util.regex.Matcher start = Pattern.compile("(?i)<head\\b[^>]*>").matcher(html);
        if (!start.find()) {
            start = Pattern.compile("(?i)<html\\b[^>]*>").matcher(html);
            if (!start.find()) throw new IOException("模型未返回桌面文档，请重试。原作品已保留。");
        }
        return CodeBook.parse(html.substring(0,start.end()) + "<meta name=\"eevee-base\">" + html.substring(start.end()), true);
    }

    static String instructions(Context c, String command, String source) {
        boolean layer = adding(c,command,source);
        return API + """
                同一个伊布主屏内长期保留一个基础场景，可同时运行多个独立功能。f.layer 表示当前为叠加功能，f.combined 表示有其他程序同时运行。
                各自有独立画布、存档与授权，看不到其他作品源码或数据。组合时由原生统一绘制图标，f.art 为空。相同手势由最上方声明者接收。
                """ + (layer ? """
                本次只写一个可叠加的桌面功能。head 加 <meta name="eevee-layer">。仅实现所要求的增量，保留主屏的背景、时钟、图标和其他功能。
                画布及 html、body 保持透明，仅在重绘时清除旧画面，不填满不透明背景。不要复制桌面、时钟、应用图标、导航栏或添加操作说明。
                scene 坐标基于原始 f.icons。各功能相对原始中心的位移、旋转、深度相加，缩放和透明度相乘。示例 {scene:f.icons.map(a=>[a.x,a.y-3,0,1.02])}。
                只画特效或菜单时返回 {scene:f.icons.map(a=>[a.x,a.y,0,1])} 并按需加 controls。不要用 immersive 或 painted。
                默认不接管点击或滑动，仅声明用户要求的手势。不请求无关的传感器、声音或音乐。菜单由真实手势触发后才开 overlay。
                """ : """
                本次只编写基础场景，在 head 加 <meta name="eevee-base">。可重绘背景和图标布局。其上可能有其他功能，不要额外抢占手势。
                """);
    }

    static String prompt(Context context, String command, String source) {
        String sound = SynthBus.requested(command) || SynthBus.uses(source)
                || command.matches("(?is).*(?:声音|声效|音符|发音|鸣叫|音乐|音频|sound|audio|synth|music).*")
                ? SynthBus.api("ee.sound")
                + "在 onDesktop 的 gesture.type 为 down 时可按最近图标或触点位置合成音效，勿等待 tap 再播放，点击应用会离开主屏。"
                + "ee.sound.enabled 表示用户已在管理中允许发声且合成总音量已开。"
                : "如需音效仅用 ee.sound，在用户开启后以 ee.sound.enabled 判断，按事件调用 ee.sound.play({freq:510,duration:.15,gain:.1})，禁止逐帧播放或使用 Web Audio。";
        return instructions(context, command, source) + DesktopSensors.api(context) + sound
                + "\n直接返回完整 HTML，内联 CSS 和 JS，不要 Markdown、解释、外链或第三方库。"
                + (source.isEmpty() ? "" : "\n原有桌面源码，保留无关功能\n" + source) + "\n用户要求\n" + command;
    }

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("desktop_task", Context.MODE_PRIVATE);
    }

    static boolean art(Context c, String source) {
        return source != null && c.getSharedPreferences("desktop_art", Context.MODE_PRIVATE)
                .getBoolean(SynthBus.key(source), false);
    }

    static void art(Context c, String source, boolean enabled) {
        c.getSharedPreferences("desktop_art", Context.MODE_PRIVATE).edit()
                .putBoolean(SynthBus.key(source), enabled).apply();
    }

    static DesktopTask get(Context c) {
        SharedPreferences s = prefs(c);
        String id = s.getString("id", "");
        String code = CodeBook.load(c, id);
        return uses(code) ? new DesktopTask(id, code, s, false) : null;
    }

    // Keep paused entries in the stack to retain their order and settings on resume.
    static List<DesktopTask> all(Context c) {
        SharedPreferences s = prefs(c);
        List<DesktopTask> tasks = new ArrayList<>();
        Set<String> seen = new LinkedHashSet<>();
        DesktopTask base = get(c);
        if (base != null) {
            tasks.add(base);
            seen.add(base.id);
        }
        for (String id : s.getString("layers", "").split(",")) {
            if (id.isEmpty() || !seen.add(id)) continue;
            String code = CodeBook.load(c, id);
            if (uses(code)) tasks.add(new DesktopTask(id, code, s, true));
            if (tasks.size() == MAX_LAYERS + (base == null ? 0 : 1)) break;
        }
        return tasks;
    }

    static DesktopTask find(Context c, String id) {
        if (id != null) for (DesktopTask task : all(c)) if (task.id.equals(id)) return task;
        return null;
    }

    private static List<String> layerIds(Context c) {
        List<String> ids = new ArrayList<>();
        for (DesktopTask task : all(c)) if (task.layer) ids.add(task.id);
        return ids;
    }

    static int layerCount(Context c) { return layerIds(c).size(); }

    // Plan the order without mutating the current desktop, including across a HOME role request.
    private static List<String> plan(Context c, String id, boolean layer, String replaceId) {
        if (!uses(CodeBook.load(c, id))) throw new IllegalArgumentException("桌面程序不存在");
        List<String> ids = layerIds(c);
        if (replaceId != null) {
            DesktopTask base = get(c);
            int index = ids.indexOf(replaceId);
            if (layer ? index < 0 : base == null || !base.id.equals(replaceId))
                throw new IllegalArgumentException("原作品已从桌面移除或位置已更改，请重新预览");
            if (!replaceId.equals(id) && (ids.contains(id) || base != null && base.id.equals(id)))
                throw new IllegalArgumentException("这份作品已在桌面上，请先移除再替换");
            if (layer) ids.set(index, id);
        } else if (!layer) ids.remove(id);
        else if (!ids.contains(id)) {
            if (ids.size() >= MAX_LAYERS)
                throw new IllegalArgumentException("最多添加 " + MAX_LAYERS + " 个桌面功能，请先移除一个");
            ids.add(id);
        }
        return ids;
    }

    static void watch(Runnable update) { listeners.add(update); }
    static void unwatch(Runnable update) { listeners.remove(update); }
    private static void publish() { for (Runnable r : new LinkedHashSet<>(listeners)) r.run(); }

    // Android may resume the preview or launch HOME directly after the role chooser.
    // Keep only a short-lived reference to the saved work, never a source from a HOME intent.
    static void stage(Context c, String id, String mode, boolean tilt) {
        stage(c, id, mode, tilt, false);
    }

    static void stage(Context c, String id, String mode, boolean tilt, boolean layer) {
        stage(c, id, mode, tilt, layer, null);
    }

    static void stage(Context c, String id, String mode, boolean tilt, boolean layer, String replaceId) {
        plan(c, id, layer, replaceId);
        prefs(c).edit().putString("pendingId", id).putString("pendingMode", mode)
                .putBoolean("pendingLayer", layer).putString("pendingReplace", replaceId)
                .putBoolean("pendingTilt", tilt).putLong("pendingSince", System.currentTimeMillis()).apply();
    }

    private static SharedPreferences.Editor clearPending(SharedPreferences.Editor edit) {
        return edit.remove("pendingId").remove("pendingMode").remove("pendingTilt")
                .remove("pendingLayer").remove("pendingReplace").remove("pendingSince");
    }

    private static boolean pending(SharedPreferences s, String id) {
        return id.equals(s.getString("pendingId", "")) || id.equals(s.getString("pendingReplace", ""));
    }

    static boolean finishChoice(Context c, String expectedId) {
        SharedPreferences s = prefs(c);
        String id = s.getString("pendingId", "");
        if (id.isEmpty() || (expectedId != null && !id.equals(expectedId))) return false;
        String mode = s.getString("pendingMode", OFF);
        boolean tilt = s.getBoolean("pendingTilt", false);
        boolean layer = s.getBoolean("pendingLayer", false);
        String replaceId = s.getString("pendingReplace", null);
        long age = System.currentTimeMillis() - s.getLong("pendingSince", 0);
        clearPending(s.edit()).apply();
        if (age < 0 || age > 180000 || !isHome(c)) return false;
        try {
            apply(c, id, mode, tilt, layer, replaceId);
            return true;
        } catch (IllegalArgumentException unavailable) { return false; }
    }

    static void apply(Context c, String id, String mode, boolean tilt) {
        apply(c, id, mode, tilt, false);
    }

    static void apply(Context c, String id, String mode, boolean tilt, boolean layer) {
        apply(c, id, mode, tilt, layer, null);
    }

    static void apply(Context c, String id, String mode, boolean tilt, boolean layer, String replaceId) {
        List<String> ids = plan(c, id, layer, replaceId);
        SharedPreferences s = prefs(c);
        SharedPreferences.Editor edit = clearPending(s.edit());
        if (layer) {
            if (id.equals(s.getString("id", ""))) removeSettings(edit.remove("id"), "");
            if (replaceId != null && !id.equals(replaceId)) removeSettings(edit, prefix(replaceId, true));
        } else {
            removeSettings(edit, prefix(id, true));
            edit.putString("id", id);
        }
        String key = prefix(id, layer);
        edit.putString("layers", String.join(",", ids))
                .putString(key + "mode", mode).putBoolean(key + "tilt", tilt)
                .remove(key + "paused").remove(key + "issue").apply();
        publish();
    }

    private static void removeSettings(SharedPreferences.Editor edit, String key) {
        edit.remove(key + "mode").remove(key + "tilt").remove(key + "paused").remove(key + "issue");
    }

    static void stop(Context c, String id) {
        if (id == null || id.isEmpty()) return;
        SharedPreferences s = prefs(c);
        SharedPreferences.Editor edit = s.edit();
        if (pending(s, id)) clearPending(edit);
        if (id.equals(s.getString("id", ""))) removeSettings(edit.remove("id"), "");
        else {
            List<String> ids = layerIds(c);
            if (!ids.remove(id)) { edit.apply(); return; }
            removeSettings(edit, prefix(id, true));
            edit.putString("layers", String.join(",", ids));
        }
        edit.apply();
        publish();
    }

    void pause(Context c, boolean value, String error) {
        DesktopTask task = find(c, id);
        if (task == null || task.layer != layer) return;
        String key = prefix(id, layer);
        SharedPreferences s = prefs(c);
        SharedPreferences.Editor edit = s.edit();
        if (pending(s, id)) clearPending(edit);
        edit.putBoolean(key + "paused", value).putString(key + "issue", error).apply();
        publish();
    }

    static void pauseAll(Context c) {
        SharedPreferences.Editor edit = clearPending(prefs(c).edit());
        for (DesktopTask task : all(c)) edit.putBoolean(prefix(task.id, task.layer) + "paused", true);
        edit.apply();
        publish();
    }

    static void raise(Context c, String id) {
        List<String> ids = layerIds(c);
        if (!ids.remove(id)) return;
        ids.add(id);
        prefs(c).edit().putString("layers", String.join(",", ids)).apply();
        publish();
    }

    static boolean isHome(Context c) {
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                RoleManager roles = c.getSystemService(RoleManager.class);
                if (roles != null && roles.isRoleAvailable(RoleManager.ROLE_HOME)) return roles.isRoleHeld(RoleManager.ROLE_HOME);
            }
            ResolveInfo info = c.getPackageManager().resolveActivity(
                    new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME), android.content.pm.PackageManager.MATCH_DEFAULT_ONLY);
            return info != null && info.activityInfo != null && c.getPackageName().equals(info.activityInfo.packageName);
        } catch (RuntimeException unavailable) { return false; }
    }

    static void settings(Activity ui) {
        try { ui.startActivity(new Intent(Settings.ACTION_HOME_SETTINGS)); }
        catch (RuntimeException unavailable) {
            try { ui.startActivity(new Intent(Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS)); }
            catch (RuntimeException unsupported) { Toast.makeText(ui, "请在系统设置中搜索「默认桌面」", Toast.LENGTH_LONG).show(); }
        }
    }

    static void samples(Activity ui) {
        DesktopManager.samples(ui);
    }

    static void open(Activity ui) {
        DesktopManager.show(ui);
    }
}
