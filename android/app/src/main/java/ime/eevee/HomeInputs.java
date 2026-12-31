package ime.eevee;

import android.Manifest;
import android.content.Context;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.View;
import android.widget.Toast;

import java.util.ArrayList;
import java.util.EnumSet;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.Set;

/** Native-only grants for one launcher. No script path to start a device. */
final class HomeInputs {
    static final int PERMISSIONS=163;
    enum Music { OFF, DEMO, LIVE }
    enum Lens { OFF, FRONT, BACK }
    record Options(int mask,boolean sound,Music music) {}
    static final Options NONE=new Options(0,false,Music.OFF);
    static final Options DEMO=new Options(0,false,Music.DEMO);
    private static final String OFF="{\"status\":\"off\",\"level\":0,\"beat\":0,\"bass\":0,\"mid\":0,\"treble\":0}";

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("home_widget_inputs",Context.MODE_PRIVATE);
    }

    // Copies of the same program have distinct IDs. A change of provider or
    // code invalidates the grant even if the tile keeps its position and ID.
    static String fingerprint(HomeLayout.Widget w,String source) {
        return SynthBus.key(w.provider+"\n"+source);
    }

    static Options read(Context c,String id,String revision) {
        Set<String> flags=prefs(c).getStringSet(id,null);
        if (flags==null || !flags.contains(revision)) return NONE;
        EnumSet<Signal> set=DesktopSensors.inputs(null,-1);
        set.removeIf(s -> !flags.contains(s.name()));
        return new Options(Signal.overlayMask(set),flags.contains("sound"),
                flags.contains("live") ? Music.LIVE : flags.contains("demo") ? Music.DEMO : Music.OFF);
    }

    static void save(Context c,String id,String revision,Options next) {
        SharedPreferences.Editor edit=prefs(c).edit();
        if (next.equals(NONE)) { edit.remove(id).apply(); return; }
        Set<String> flags=new HashSet<>();
        flags.add(revision);
        for (Signal s:DesktopSensors.inputs(c,next.mask)) flags.add(s.name());
        if (next.sound) flags.add("sound");
        if (next.music==Music.LIVE) flags.add("live");
        if (next.music==Music.DEMO) flags.add("demo");
        edit.putStringSet(id,flags).apply();
    }

    static void cleanup(Context c,HomeLayout current,HomeLayout undo) {
        Set<String> keep=new HashSet<>();
        for (HomeLayout layout:new HomeLayout[]{current,undo}) if (layout!=null)
            for (HomeLayout.Widget w:layout.widgets) if (w.local()) keep.add(w.idKey);
        SharedPreferences.Editor edit=prefs(c).edit();
        for (String id:prefs(c).getAll().keySet()) if (!keep.contains(id)) edit.remove(id);
        edit.apply();
    }

    private final LauncherActivity ui;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final LinkedHashMap<HomeWorkTile,Endpoint> active=new LinkedHashMap<>();
    private boolean foreground, demo, closed;
    private CodeCamera camera;
    private Endpoint capturing;
    private Action action;
    private record Action(Endpoint endpoint,Options options,Lens lens,long deadline) {}
    private boolean awaitingPermission;

    HomeInputs(LauncherActivity ui) { this.ui=ui; }

    final class Endpoint {
        final HomeWorkTile tile;
        final HomeLayout.Widget widget;
        final HomeCodeWidget code;
        final HomeEffectWidget fx;
        final String source, revision;
        Options options, running=NONE;
        DesktopSensors sensors;

        Endpoint(HomeWorkTile tile,View guest,String source) {
            this.tile=tile;
            widget=(HomeLayout.Widget)tile.getTag();
            this.source=source;
            code=guest instanceof HomeCodeWidget program ? program : null;
            fx=guest instanceof HomeEffectWidget effect ? effect : null;
            revision=fingerprint(widget,source);
            options=read(ui,widget.idKey,revision);
        }

        boolean visible() {
            return !closed && foreground && active.get(tile)==this && tile.isShown()
                    && tile.getWindowVisibility()==View.VISIBLE && !ui.isFinishing() && !ui.isDestroyed();
        }

        void apply(Options next) {
            if (next.equals(running)) return;
            Options old=running;
            running=next;
            if (code!=null) {
                code.sound(next.sound);
                if (old.mask!=next.mask) {
                    if (sensors!=null) sensors.close();
                    sensors=null;
                    if (next.mask==0) code.sensors("{}");
                    else sensors=new DesktopSensors(tile,source,next.mask,code::sensors);
                }
            } else fx.inputs(next.mask,next.sound);
            if (next.music!=old.music) music(OFF);
        }

        void music(String sample) {
            if (code!=null) code.music(sample);
            else fx.music(sample);
        }
    }

    void attach(HomeWorkTile tile,View guest,String source) {
        if (closed || source==null || source.isEmpty()) return;
        active.put(tile,new Endpoint(tile,guest,source));
        update();
    }

    void detach(HomeWorkTile tile) {
        Endpoint old=active.remove(tile);
        if (old==null) return;
        if (action!=null && action.endpoint==old) action=null;
        if (capturing==old) stopCamera();
        old.apply(NONE);
        update();
    }

    Endpoint find(HomeLayout.Widget w) {
        for (Endpoint e:active.values()) if (e.widget.idKey.equals(w.idKey)) return e;
        return null;
    }

    void focus(boolean value) {
        foreground=value;
        update();
        if (value) complete();
    }

    private boolean permission(String name) {
        return ui.checkSelfPermission(name)==PackageManager.PERMISSION_GRANTED;
    }

    void configure(Endpoint e,Options next,Lens lens) {
        if (closed || active.get(e.tile)!=e || awaitingPermission) return;
        if (e.code==null || !e.source.contains("onCamera")) lens=Lens.OFF;
        ArrayList<String> needed=new ArrayList<>();
        if (next.music==Music.LIVE && !permission(Manifest.permission.RECORD_AUDIO)) needed.add(Manifest.permission.RECORD_AUDIO);
        if (lens!=Lens.OFF && !permission(Manifest.permission.CAMERA)) needed.add(Manifest.permission.CAMERA);
        action=new Action(e,next,lens,SystemClock.uptimeMillis()+60000);
        if (needed.isEmpty()) { complete(); return; }
        awaitingPermission=true;
        try { ui.requestPermissions(needed.toArray(new String[0]),PERMISSIONS); }
        catch (RuntimeException unavailable) { permissionResult(); }
    }

    void permissionResult() {
        awaitingPermission=false;
        complete();
    }

    private void complete() {
        if (action==null || awaitingPermission || !foreground || !ui.hasWindowFocus()) return;
        Action a=action;
        action=null;
        Endpoint e=a.endpoint;
        if (!e.visible() || SystemClock.uptimeMillis()>a.deadline) return;
        if (e.code!=null && !e.source.equals(CodeBook.load(ui,HomeWork.codeId(e.widget)))) return;
        Options next=a.options;
        if (next.music==Music.LIVE && !permission(Manifest.permission.RECORD_AUDIO)) {
            next=new Options(next.mask,next.sound,Music.OFF);
            message("未获录音权限，可改用演示节拍");
        }
        save(ui,e.widget.idKey,e.revision,next);
        e.options=next;
        update();
        if (a.lens!=Lens.OFF) {
            if (!permission(Manifest.permission.CAMERA)) message("未获相机权限，其他选择已保存");
            else startCamera(e,a.lens==Lens.FRONT);
        }
    }

    void update() {
        if (capturing!=null && (!capturing.visible() || !permission(Manifest.permission.CAMERA))) stopCamera();
        boolean needDemo=false, needLive=false;
        for (Endpoint e:active.values()) {
            Options next=e.visible() ? e.options : NONE;
            if (next.music==Music.LIVE && !permission(Manifest.permission.RECORD_AUDIO))
                next=new Options(next.mask,next.sound,Music.OFF);
            e.apply(next);
            needDemo |= next.music==Music.DEMO;
            needLive |= next.music==Music.LIVE;
        }
        if (needDemo!=demo) {
            demo=needDemo;
            if (demo) main.post(tick); else main.removeCallbacks(tick);
        }
        ui.widgetPlayback(needLive);
    }

    void playback(String json) {
        if (closed) return;
        deliver(Music.LIVE,json);
        if (json.contains("\"unavailable\"") || json.contains("\"permission\""))
            message("当前无法读取播放频谱，可改用演示节拍");
    }

    private void deliver(Music mode,String json) {
        for (Endpoint e:active.values()) if (e.running.music==mode && e.visible()) e.music(json);
    }

    private final Runnable tick=new Runnable() {
        @Override public void run() {
            if (!demo || closed) return;
            deliver(Music.DEMO,LauncherActivity.demoFrame(SystemClock.uptimeMillis()));
            main.postDelayed(this,50);
        }
    };

    private void startCamera(Endpoint e,boolean front) {
        stopCamera();
        if (!e.visible() || e.code==null) return;
        capturing=e;
        camera=new CodeCamera(ui,frame -> {
            if (capturing!=e) return;
            if (!e.visible() || !permission(Manifest.permission.CAMERA)) { stopCamera(); return; }
            e.code.camera(frame);
        },reason -> {
            if (capturing==e) { stopCamera(); message(reason); }
        });
        e.tile.cameraControl(this::stopCamera);
        camera.start(front);
    }

    void stopCamera() {
        if (camera==null) return;
        camera.stop();
        camera=null;
        Endpoint old=capturing;
        capturing=null;
        old.code.camera(null);
        old.tile.cameraControl(null);
    }

    void close() {
        closed=true;
        action=null;
        focus(false);
        active.clear();
        main.removeCallbacksAndMessages(null);
    }

    private void message(String text) { Toast.makeText(ui,text,Toast.LENGTH_LONG).show(); }
}
