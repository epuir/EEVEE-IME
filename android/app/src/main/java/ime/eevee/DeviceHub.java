package ime.eevee;

import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Looper;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.LinkedHashMap;
import java.util.Map;
import java.util.concurrent.atomic.AtomicBoolean;

/** Scoped to one actual runtime view. No Android handles are passed to the page. */
final class DeviceHub implements AutoCloseable {
    private final CodeRunActivity ui;
    private final CodeView view;
    private final ScenePorts scene;
    private final SystemPorts system;
    private WorkspacePorts workspace;
    private ExternalPorts external;
    private boolean closed;
    private int epoch;
    private final Map<Integer,DeviceChannel.Result> pending=new LinkedHashMap<>();
    private int ticket;

    DeviceHub(CodeRunActivity page,CodeView owner,String id,JSONArray capabilities) {
        ui=page;
        view=owner;
        Context app=owner.getContext().getApplicationContext();
        scene=new ScenePorts(app,ui,owner,id,this::emit);
        system=new SystemPorts(ui,owner,id,this::emit);
        describe(app,ui!=null,capabilities);
    }

    static void describe(Context c,boolean app,JSONArray caps) {
        PackageManager pm=c.getPackageManager();
        SystemPorts.describe(c,app,caps);
        caps.put("system").put("media").put("notifications");
        if (ScenePorts.motor(c)!=null) caps.put("haptics");
        if (!app) return;
        caps.put("directory").put("calendar");
        if (pm.hasSystemFeature(PackageManager.FEATURE_BLUETOOTH_LE)) caps.put("ble");
        if (pm.hasSystemFeature(PackageManager.FEATURE_USB_HOST)) caps.put("usb");
        if (pm.hasSystemFeature(PackageManager.FEATURE_MIDI)) caps.put("midi");
        if (pm.hasSystemFeature(PackageManager.FEATURE_NFC)) caps.put("nfc");
    }

    private void emit(String topic,JSONObject packet) {
        if (Looper.myLooper()!=Looper.getMainLooper()) {
            view.post(()->emit(topic,packet));
            return;
        }
        if (closed || !view.ready()) return;
        try {
            view.runtimeEvent('N', new JSONObject().put("topic",topic)
                    .put("from","device").put("value",packet).toString());
        } catch (JSONException ignored) { }
    }

    static boolean handles(String op) {
        if (SystemPorts.handles(op)) return true;
        return switch(op) {
            case "system","media","notifications","haptics","directory","calendar","usb","ble","midi","nfc" -> true;
            default -> false;
        };
    }

    void request(String op,JSONObject args,DeviceChannel.Result reply) {
        if (pending.size()>=16) { reply.finish(null,"请等待上一次设备请求"); return; }
        final int token=++ticket;
        final int session=epoch;
        AtomicBoolean answered=new AtomicBoolean();
        DeviceChannel.Result once=(value,error)->{
            if (!answered.compareAndSet(false,true)) return;
            Runnable deliver=()->{
                if (!closed && session==epoch && pending.remove(token)!=null) reply.finish(value,error);
            };
            if (Looper.myLooper()==Looper.getMainLooper()) deliver.run();
            else view.post(deliver);
        };
        pending.put(token,reply);
        try {
            String action=args.optString("action");
            boolean needsTap=SystemPorts.handles(op) ? system.needsTap(op,args) : "connect".equals(action) || "choose".equals(action) ||
                    ((op.equals("directory") || op.equals("calendar")) && !"list".equals(action) && !"close".equals(action));
            boolean tap=needsTap && ui!=null && ui.active(view) && view.takeTap();
            if (SystemPorts.handles(op)) {
                system.request(op,args,tap,once);
            } else if (op.equals("media") || op.equals("notifications") || op.equals("system") || op.equals("haptics")) {
                scene.request(op,args,tap,once);
            } else if (ui==null || !ui.active(view)) {
                once.finish(null,"请在伊布终端的作品主窗口前台操作");
            } else if (op.equals("directory") || op.equals("calendar")) {
                if (workspace==null) workspace=new WorkspacePorts(ui,this::emit);
                workspace.request(op,args,tap,once);
            } else {
                if (external==null) external=new ExternalPorts(ui,this::emit);
                external.request(op,args,tap,once);
            }
        } catch (Exception e) {
            once.finish(null,e instanceof java.io.IOException || e instanceof IllegalArgumentException ?
                    e.getMessage()==null?"参数无效":e.getMessage() : "设备暂不可用，请检查连接和授权");
        }
    }

    boolean picking() { return system.picking() || scene.picking() || external!=null&&external.picking() || workspace!=null&&workspace.picking(); }
    boolean permission(int code,String[] permissions,int[] grants) {
        return external!=null&&external.permission(code,permissions,grants) ||
                workspace!=null&&workspace.permission(code,permissions,grants);
    }
    boolean result(int code,int result,Intent data) {
        return system.result(code,result,data) || scene.result(code,result,data) || external!=null&&external.result(code,result,data) ||
                workspace!=null&&workspace.result(code,result,data);
    }
    void visibility(boolean visible) { if (!closed) scene.visibility(visible); }
    void resume() {
        if (closed) return;
        scene.resume();
        system.resume();
        if (external!=null) external.resume();
        if (workspace!=null) workspace.resume();
    }
    void pause() {
        scene.pause();
        system.pause();
        if (external!=null) external.pause();
        if (workspace!=null) workspace.pause();
    }
    void manage() {
        if (ui!=null) scene.manage(this::reset,(workspace!=null?workspace.connections():"")
                +(external!=null?external.connections():""),system.summary());
    }
    void reset() {
        stopPorts();
        system.reset();
        scene.reset();
        emit("devices",state("disconnected"));
    }
    static JSONObject state(String event) {
        try { return new JSONObject().put("event",event); }
        catch (JSONException impossible) { return new JSONObject(); }
    }
    private void stopPorts() {
        epoch++;
        if (external!=null) { external.close();external=null; }
        if (workspace!=null) { workspace.close();workspace=null; }
        if (!closed) for (DeviceChannel.Result reply:pending.values()) reply.finish(null,"已断开联动");
        pending.clear();
    }
    @Override public void close() {
        closed=true;
        stopPorts();
        system.close();
        scene.close();
    }
}
