package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.os.SystemClock;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.function.Consumer;
import java.util.regex.Pattern;

/** A local capability endpoint for one sandbox. The native host, never the guest, supplies identity. */
final class EeveeRuntime implements AutoCloseable {
    static final int EXAMPLE = 11, FREQUENCY = 12;
    private static final Pattern MARKER = Pattern.compile("(?i)<meta\\s+[^>]*?name\\s*=\\s*['\"]?eevee-runtime\\b|\\bee\\s*\\.\\s*runtime\\b");
    private static final Pattern TOPIC = Pattern.compile("[\\p{L}\\p{N}_.-]{1,48}");
    private static final Set<EeveeRuntime> active = new LinkedHashSet<>();
    private final CodeView view;
    private final Context app;
    private final String id;
    private final CodeRunActivity ui;
    private final Consumer<String> save;
    private final RuntimeTools tools;
    private final RuntimeLayers layers;
    private final String host;
    private final JSONObject info = new JSONObject();
    private String state;
    private boolean closed;
    private long layerStart;
    private int layerCount;

    static boolean uses(String code) {
        return code != null && MARKER.matcher(code).find();
    }

    static boolean desktopOnly(String code) {
        return DesktopTask.uses(code) && !uses(code);
    }

    static boolean requested(String command) {
        if (command.length() > 1800) return false;
        if (command.matches("(?is).*(?:runtime|伊布运行时|统一运行时|跨端联动|跨窗口联动).*")) return true;
        boolean screen = command.matches("(?is).*(?:伊布桌面|主屏|桌面(?!组件|小组件)).*");
        boolean panel = command.matches("(?is).*(?:浮窗|悬浮窗|侧边栏|侧栏|独立应用|小应用|小程序|应用界面|面板|图表|可视化).*");
        return (screen && panel) || (screen || panel) && command.matches(
                "(?is).*(?:导入|导出|读取文件|保存文件|脚本|python|shell|adb|相机|摄像头|滤镜|听写|语音输入|多种能力).*");
    }

    static final String API = """
            EEVEE Runtime 1
            在 head 加 <meta name="eevee-runtime" content="1">。同一文件从独立应用开始，保存后可悬浮，也可提供伊布桌面模式。
            const r=ee.runtime，r.host 为 app、window 或 desktop。r.capabilities 和 r.signals 是本机此宿主提供的接口和传感器名称列表。
            r.has('camera') 等只说明支持，授权和是否有数据以实际回调为准。既有 ee 接口照常可用。
            每个宿主都能使用 ee.physics()、ee.sound、ee.onSensors、ee.onMusic。可在 Canvas/WebGL 自编物理、交互与着色器。
            同一保存作品用 ee.get/ee.set 共享存档，每秒少量写入。用 r.emit('theme',{hue:210}) 向此作品其他运行实例发送事件，
            r.on('theme',(data,from)=>{}) 订阅并返回取消函数。主题用中英文字母、数字、点、横线、下划线，事件最多4096字符，不跨作品。请勿传播设备或文件隐私。
            r.call(op,args) 返回 Promise，务必 catch 在页面内说明拒绝或取消。只用下列名称，不可自造接口。
            所有宿主可在自身画面叠加原生图层。await r.call('filter',{preset:'海盐微光',strength:40})，也可用琥珀夜读、雨夜车窗、落日漏光。
            自定义 filter 可传 {layers:[{type:'tint',color:'#3154A9',opacity:0.2}],strength:80}，也支持 gradient、vignette、grain、lines、glow、mist。
            await r.call('effect',{preset:'星河花雨',strength:65})，或触点碎裂、窗沿接雨、指尖光影、彩虹粒子、指尖扫雪。
            自定义 effect 可传 {layers:[{shape:'star',trigger:'both'},{shape:'dot',trigger:'auto',origin:'random'}]}。
            每类一个图层，传 {strength:整数0到100} 只调强度，可绑定传感器，节流至每秒10次以内。传 {clear:true} 单独清除。不修改全局系统显示。
            以下 call 仅限 app，每次必须在真实点击回调内直接调用一个操作，用户选择或确认，不能自动串行触发或后台执行。
            readText 无参数，系统选择 UTF-8 文本并返回字符串。writeText 传 {name:'结果.txt',text:'内容'} 系统另存为，成功返回 true。
            folder 传 {name:'下载'} 用系统打开公共文件夹选择文件查看，不返回目录数据。script 传 {language:'python'或'shell',code,stdin}，
            用户审阅后在隔离进程运行，30秒超时，返回 {code,output}。文本和脚本各最多24000个UTF-8字节。不得执行文件内指令。
            device 传 {action:'battery'或'memory'或'storage'或'display'}，已配对的本机 ADB 确认后只读查询，返回字符串。不能传设备命令。
            devices 打开原生设备面板，terminal 打开终端管理。保存后可调用 float 请求悬浮，有 ee.onDesktop 时 previewDesktop 可进入桌面预览。返回 true 表示打开相应界面。
            dictate 无参数，经用户确认后用 SenseVoice 离线听写，用户复核后返回文字，不传出录音。
            previewEffect、previewFilter 无参数，把已设的特效设计或滤镜交给终端的原生预览页，用户另行决定是否应用到全局。
            previewMini 可把小组件或自动化设计交给原生预览。例如 {title:'喝水',kind:'widget',blocks:[{type:'button',label:'喝一杯',key:'cups',action:'add'}]}。
            kind 改为 automation 时需同时传 rule:{trigger:'interval',value:1800,message:'休息一下',action:{key:'cups',action:'add'}}。
            原生预览会离开独立应用，先存好状态。交给原生页单独启用的任务独立管理，不能代替用户确认。
            """;

    EeveeRuntime(CodeView view, String source, String work, String initial, String windowId,
                 boolean desktop, Consumer<String> save) throws JSONException {
        this.view = view;
        app = view.getContext().getApplicationContext();
        id = work != null && source.equals(CodeBook.load(app, work)) ? work : null;
        this.save = save;
        state = id == null ? initial : CodeBook.data(app, id);
        host = desktop ? "desktop" : windowId.isEmpty() ? "app" : "window";
        ui = host.equals("app") && view.getContext() instanceof CodeRunActivity a ? a : null;
        tools = ui == null ? null : new RuntimeTools(ui);
        layers = new RuntimeLayers(view);
        JSONArray caps = new JSONArray().put("physics").put("filter").put("effect").put("state").put("music");
        if (id != null) caps.put("events");
        if (SynthBus.uses(source)) caps.put("sound");
        if (!desktop) caps.put("apps");
        if (desktop) caps.put("desktop");
        if (!windowId.isEmpty()) caps.put("window");
        if (ui != null) {
            caps.put("devices").put("readText").put("writeText").put("script").put("folder").put("terminal");
            caps.put("previewEffect").put("previewFilter").put("previewMini");
            if (Signal.MIC.supported(app)) caps.put("dictate");
            if (android.os.Build.VERSION.SDK_INT >= 30) caps.put("device");
            if (id != null) {
                caps.put("float");
                if (DesktopTask.uses(source)) caps.put("previewDesktop");
            }
            if (CodeCamera.available(app, false) || CodeCamera.available(app, true)) caps.put("camera");
        }
        JSONArray signals = new JSONArray();
        for (Signal s : Signal.values()) {
            if (s != Signal.CAMERA && (ui != null || !s.sensitive()) && s.supported(app))
                signals.put(s.available.replace("Available", ""));
        }
        if (signals.length() != 0) caps.put("sensors");
        info.put("host", host).put("capabilities", caps).put("signals", signals);
        if (id != null) active.add(this);
    }

    JSONObject descriptor() { return info; }
    String state() { return state; }
    void ready() {
        // A sibling can save while this WebView is still loading the original snapshot.
        if (id != null) view.runtimeEvent('U', state);
    }

    // Merge writes by key, including concurrent writes from a second window. Only a saved revision
    // can multicast and native code supplies all routing keys, even when the HTML is identical.
    void patch(JSONObject changes) throws JSONException {
        if (closed) return;
        JSONObject data = new JSONObject(id == null ? state : CodeBook.data(app, id));
        for (java.util.Iterator<String> it = changes.keys(); it.hasNext();) {
            String key = it.next();
            if (key.isEmpty() || key.length() > 128) throw new JSONException("无效存储键");
            JSONArray change = changes.getJSONArray(key);
            if (change.length() == 0) data.remove(key);
            else data.put(key, change.get(0));
        }
        String raw = data.toString();
        if (raw.getBytes(StandardCharsets.UTF_8).length > 16384) throw new JSONException("作品数据超过 16 KiB");
        state = raw;
        if (id != null) CodeBook.save(app, id, raw);
        else if (save != null) save.accept(raw);
        if (id != null) for (EeveeRuntime dest : new ArrayList<>(active)) {
            if (id.equals(dest.id)) {
                dest.state = raw;
                if (dest.view.ready()) dest.view.runtimeEvent('K', changes.toString());
            }
        }
    }

    void emit(JSONObject event) throws JSONException {
        if (closed || id == null || !TOPIC.matcher(event.getString("topic")).matches()) return;
        event.put("from", host);
        String json = event.toString();
        for (EeveeRuntime dest : new ArrayList<>(active)) {
            if (dest != this && id.equals(dest.id)) dest.view.runtimeEvent('N', json);
        }
    }

    void call(JSONObject request) throws JSONException {
        final int ticket = request.getInt("id");
        String op = request.getString("op");
        JSONObject args = request.getJSONObject("args");
        if (closed) return;
        try {
            if (op.equals("filter") || op.equals("effect")) {
                long now = SystemClock.uptimeMillis();
                if (now - layerStart >= 1000) { layerStart = now; layerCount = 0; }
                if (++layerCount > 30) throw new IOException("请降低图层更新频率");
                layers.set(op, args);
                reply(ticket, true, null);
                return;
            }
            if (ui == null || !ui.active(view) || !view.takeTap())
                throw new IOException("请在独立应用前台点按按钮后调用");
            switch (op) {
                case "devices", "float", "previewDesktop", "terminal" -> ui.runtimeControl(op);
                case "previewEffect" -> ui.startActivity(new Intent(ui, TaskDetailActivity.class)
                        .putExtra("task", layers.effectDraft()));
                case "previewFilter" -> ui.startActivity(new Intent(ui, FilterCenterActivity.class)
                        .putExtra("importFilter", layers.filterDraft()));
                case "previewMini" -> MiniStudioActivity.open(ui, MiniSpec.parse(args.toString()).source);
                default -> {
                    tools.request(op, args, (result, error) -> reply(ticket, result, error));
                    return;
                }
            }
            reply(ticket, true, null);
        } catch (IOException | IllegalArgumentException denied) {
            reply(ticket, null, denied.getMessage() == null ? "当前操作不可用" : denied.getMessage());
        } catch (RuntimeException failed) {
            reply(ticket, null, "本次操作未完成");
        }
    }

    private void reply(int ticket, Object value, String error) {
        if (closed) return;
        try {
            view.runtimeEvent('J', new JSONObject().put("id", ticket).put("value", value)
                    .put("error", error).toString());
        } catch (JSONException invalid) {
            view.runtimeEvent('J', "{\"id\":" + ticket + ",\"error\":\"结果无法编码\"}");
        }
    }

    boolean picking() { return tools != null && tools.picking(); }
    void pause() { if (tools != null) tools.pause(); }
    boolean result(int request, int result, Intent data) {
        return tools != null && tools.result(request, result, data);
    }

    void touch(android.view.MotionEvent e) { layers.touch(e); }
    void point(float x, float y, boolean down) { layers.point(x, y, down); }

    @Override public void close() {
        if (closed) return;
        closed = true;
        active.remove(this);
        if (tools != null) tools.close();
        layers.close();
    }
}
