package ime.eevee;

import android.app.KeyguardManager;
import android.os.PowerManager;
import android.view.View;
import android.widget.CheckBox;
import android.widget.LinearLayout;
import android.widget.RadioButton;
import android.widget.RadioGroup;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import ime.eevee.CodeDeviceMemory.Choice;

import org.json.JSONObject;
import java.util.ArrayList;
import java.util.EnumSet;
import java.util.List;

/** Resume only a user-selected set while the foreground work has focus. Never prompt on restore. */
final class CodeDevices {
    private static final int GRANT = 6071;
    private final Page ui;
    private final CodeView program;
    private final CodeDeviceMemory memory;
    private final TextView info;
    private final SensorFrame frame = new SensorFrame();
    private final SensorFeed feed;
    private final EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
    private CodeCamera camera;
    private final android.widget.Button shutter;
    private String requestedId;
    private NativeFinder finder;
    private JSONObject viewport;
    private boolean recording, allowSave, samples, hasOutput;
    private boolean front, vision, foreground, dirty, permissionReady;
    private boolean rememberRequest, restorePending, videoAudio;
    private Choice requested;

    CodeDevices(Page page, CodeView view, TextView status, android.widget.Button shutter,
                CodeDeviceMemory memory) {
        this.shutter=shutter;
        this.memory=memory;
        ui = page;
        program = view;
        info = status;
        feed = new SensorFeed(view, (signal, values) -> {
            if (!enabled.contains(signal)) return;
            frame.sample(signal, values);
            if (dirty) return;
            dirty = true;
            program.postOnAnimation(this::flush);
        });
        info.setOnClickListener(v -> { forget();program.disconnectLinks(); });
        info.setFilterTouchesWhenObscured(true);
        info.setVisibility(View.GONE);
    }

    private void flush() {
        dirty = false;
        if (foreground && !enabled.isEmpty()) program.sensors(frame.json());
    }

    private CheckBox choice(LinearLayout panel, String title, boolean active, boolean available) {
        CheckBox box = new CheckBox(ui);
        box.setText(available ? title : ui.getString(R.string.code_unsupported, title));
        box.setTextColor(available ? ui.INK : ui.MUTED);
        box.setEnabled(available);
        box.setChecked(active && available);
        box.setFilterTouchesWhenObscured(true);
        panel.addView(box, -1, -2);
        return box;
    }

    void choose(String source) {
        if (!program.ready()) { toast("请等程序加载完成再开启设备"); return; }
        LinearLayout panel = ui.column();
        panel.setPadding(ui.dp(18), ui.dp(4), ui.dp(18), ui.dp(10));
        panel.setBackgroundColor(ui.PAPER);
        ui.add(panel, ui.text("仅向可信作品开放。相机和传感器离开前台会关闭。所有联动可在此撤销。", 13, ui.MUTED, false), 6);
        if (EeveeRuntime.uses(source)) {
            android.widget.Button links=ui.button("作品联动授权",ui.CLAY,ui.WASH,v->program.manageLinks());
            links.setFilterTouchesWhenObscured(true);
            ui.add(panel,links,10);
        }
        EnumSet<Signal> suggested = Signal.requested(source);
        suggested.addAll(enabled);
        boolean cameraFirst = camera != null || source.contains("onCamera") || source.contains("ee.camera") || suggested.contains(Signal.CAMERA);
        LinearLayout more = ui.column();
        LinearLayout cameraPanel = cameraFirst ? panel : more;
        ui.add(cameraPanel, ui.text("摄像头", 16, ui.INK, true), 14);
        RadioGroup lenses = new RadioGroup(ui);
        lenses.setOrientation(LinearLayout.HORIZONTAL);
        RadioButton[] items = new RadioButton[3];
        for (int i=0; i<3; i++) {
            RadioButton lens = new RadioButton(ui);
            lens.setId(View.generateViewId());
            lens.setText(i == 0 ? "关闭" : i == 1 ? "后置" : "前置");
            lens.setTextColor(ui.INK);
            lens.setFilterTouchesWhenObscured(true);
            lens.setEnabled(i == 0 || CodeCamera.available(ui, i == 2));
            if (!lens.isEnabled()) lens.setAlpha(.4f);
            lenses.addView(lens, new RadioGroup.LayoutParams(0, ui.dp(46), 1));
            items[i] = lens;
        }
        lenses.check(items[camera == null ? 0 : front ? 2 : 1].getId());
        ui.add(cameraPanel, lenses, 0);
        CheckBox recognize = choice(cameraPanel, "视觉识别 · 手势与人脸位置", vision, true);
        CheckBox sound=choice(cameraPanel,"录像时收音 · 仅写入视频",videoAudio,true);
        List<String> back=CodeCamera.lenses(ui,false), selfie=CodeCamera.lenses(ui,true);
        android.widget.Spinner cameras=new android.widget.Spinner(ui);
        cameraPanel.addView(cameras,-1,-2);
        Runnable refresh=()->{
            List<String> ids=items[2].isChecked()?selfie:back;
            List<String> labels=new ArrayList<>();
            for(String id:ids)labels.add("镜头 "+id+(id.equals(ids.get(0))?" · 默认":""));
            cameras.setAdapter(new android.widget.ArrayAdapter<>(ui,android.R.layout.simple_spinner_dropdown_item,labels));
            cameras.setSelection(Math.max(0,ids.indexOf(requestedId)));
            cameras.setVisibility(!items[0].isChecked() && ids.size()>1?View.VISIBLE:View.GONE);
            recognize.setEnabled(!items[0].isChecked());
            sound.setEnabled(!items[0].isChecked() && viewport!=null);
            sound.setVisibility(viewport==null?View.GONE:View.VISIBLE);
        };
        refresh.run();
        lenses.setOnCheckedChangeListener((r,i)->refresh.run());
        ui.add(cameraPanel, ui.text("开启后作品可读取实时画面、调整镜头和补光。顶部可直接拍高清原片，录像默认静音。视觉识别仅在本机运行。", 12, ui.MUTED, false), 2);
        suggested.remove(Signal.CAMERA);
        if (!suggested.isEmpty()) ui.add(panel, ui.text("相关传感器", 16, ui.INK, true), 14);
        List<CheckBox> fields = new ArrayList<>();
        for (Signal s : Signal.values()) {
            if (s == Signal.CAMERA) continue;
            LinearLayout group = suggested.contains(s) ? panel : more;
            CheckBox box = choice(group, s.title + (s == Signal.MIC ? " · 麦克风" : s == Signal.SPEED ? " · GPS" : ""),
                    enabled.contains(s), s.supported(ui));
            fields.add(box);
            if (s.sensitive()) ui.add(group, ui.text(s.description, 12, ui.MUTED, false), 0);
        }
        if (more.getChildCount() > 0) {
            if (cameraFirst || !suggested.isEmpty()) {
                more.setVisibility(View.GONE);
                android.widget.Button expand = ui.button("更多设备", ui.CLAY, ui.WASH, null);
                expand.setOnClickListener(v -> {
                    boolean open = more.getVisibility() != View.VISIBLE;
                    more.setVisibility(open ? View.VISIBLE : View.GONE);
                    expand.setText(open ? "收起其他设备" : "更多设备");
                });
                ui.add(panel, expand, 8);
            }
            ui.add(panel, more, 0);
        }
        CheckBox remember = choice(panel, memory.persistent() ? "记住此作品的设备" : "返回本次预览时恢复设备",
                memory.read() != null, true);
        ui.add(panel, ui.text((memory.persistent() ? "下次打开时" : "关闭预览前，切回时") +
                "自动开启所选设备。点「全部关闭」可清除选择。", 12, ui.MUTED, false), 0);
        ScrollView wrap = new ScrollView(ui);
        wrap.addView(panel);
        Prompt d = new Prompt.Builder(ui).setTitle("作品使用的设备").setView(wrap)
                .setNegativeButton("取消", null).setNeutralButton("全部关闭", (a,w) -> { forget();program.disconnectLinks(); })
                .setPositiveButton("应用选择", (a,w) -> {
                    EnumSet<Signal> keep = EnumSet.noneOf(Signal.class);
                    int index = 0;
                    for (Signal signal : Signal.values())
                        if (signal != Signal.CAMERA && fields.get(index++).isChecked()) keep.add(signal);
                    List<String> ids=items[2].isChecked()?selfie:back;
                    int lensIndex=cameras.getSelectedItemPosition();
                    String cameraId=lensIndex>=0 && lensIndex<ids.size()?ids.get(lensIndex):null;
                    boolean audio=!items[0].isChecked() && sound.isEnabled() && sound.isChecked();
                    if(audio && keep.contains(Signal.MIC))toast("录像收音时不同时采集声音频段");
                    request(new Choice(keep, items[1].isChecked() ? 1 : items[2].isChecked() ? 2 : 0,
                            cameraId, recognize.isChecked(), audio), remember.isChecked());
                }).show();
        MiniService.protect(d);
        d.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void forget() {
        memory.remember(null);
        stop();
    }

    private void request(Choice selection, boolean remember) {
        // Discard the previous grant first, even if the OS prompt is then denied or interrupted.
        forget();
        requested = selection;
        rememberRequest = remember;
        List<String> missing = new ArrayList<>();
        if (selection.audio() && !Signal.MIC.granted(ui)) missing.add(Signal.MIC.permission);
        if (selection.lens() != 0 && !Signal.CAMERA.granted(ui)) missing.add(Signal.CAMERA.permission);
        for (Signal s : selection.signals()) if (!s.granted(ui)) java.util.Collections.addAll(missing, s.permissions());
        if (missing.isEmpty()) {
            permissionReady = true;
            activate();
        } else {
            try { ui.requestPermissions(missing.toArray(new String[0]), GRANT); }
            catch (RuntimeException denied) { stop(); toast("无法申请权限，请检查系统设置"); }
        }
    }

    void granted(int code) {
        if (code != GRANT || requested == null) return;
        permissionReady = true;
        activate();
    }

    void resume() {
        foreground = true;
        restorePending = requested == null;
        activate();
    }

    void pause() { foreground = restorePending = false; release(); }

    void stop() {
        requested = null;
        permissionReady = restorePending = false;
        release();
    }

    // The permission result, WebView ready message, onResume and window focus can arrive in any order.
    void activate() {
        if (requested == null && !restorePending || requested != null && !permissionReady) return;
        if (!active() || !program.hasWindowFocus()) return;
        boolean restoring = requested == null;
        Choice selection = restoring ? memory.read() : requested;
        requested = null;
        permissionReady = restorePending = false;
        if (selection == null) return;
        Choice granted = selection.available(ui);
        if (restoring ? !selection.equals(granted) : rememberRequest) memory.remember(granted);
        if (!selection.equals(granted)) toast("部分设备不可用或授权已失效，请在「设备」中重新选择");
        enabled.addAll(granted.signals());
        feed.start(enabled);
        requestedId = granted.cameraId();
        if (granted.lens() != 0) {
            front = granted.lens() == 2;
            vision = granted.vision();
            videoAudio = granted.audio();
            startCamera();
        }
        update();
    }

    private boolean active() {
        return foreground && program.ready() && !ui.isFinishing() && !ui.isDestroyed() &&
                program.isShown() && ui.getSystemService(PowerManager.class).isInteractive() &&
                !ui.getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    void shutter() {
        if(camera!=null && active() && program.hasWindowFocus())
            camera.command(recording?"stop":"photo",new JSONObject());
    }

    void operation(JSONObject command) {
        if(command==null)return;
        String action=command.optString("action");
        JSONObject args=command.optJSONObject("options");
        if(args==null)args=new JSONObject();
        if("preview".equals(action)) {
            boolean first=viewport==null;
            viewport=args;
            samples|=args.optBoolean("samples");
            if(finder!=null) {
                finder.bounds(viewport);
                if(camera!=null)camera.geometryChanged();
            }
            if(first && camera!=null && !recording && active())startCamera();
            return;
        }
        if("samples".equals(action)) {
            boolean start=!samples && finder!=null && !recording;
            samples=true;
            if(start && active())startCamera();
            return;
        }
        if(camera==null || !active() || !program.hasWindowFocus() || !Signal.CAMERA.granted(ui))return;
        if("set".equals(action)) {
            if(args.has("torch") && !program.takeTap())args.remove("torch");
            if(finder!=null && (args.has("matrix") || args.optBoolean("reset")))finder.color(args.optJSONArray("matrix"));
            camera.command(action,args);
        } else if("stop".equals(action)) {
            if(recording)camera.command(action,args);
        } else if(("photo".equals(action) || "record".equals(action)) && program.takeTap()) {
            if(allowSave)camera.command(action,args);
            else {
                long current=generation;
                final JSONObject options=args;
                Runnable cancel=()->{
                    if(generation==current)program.event('F',"{\"event\":\"error\",\"message\":\"本次拍摄已取消\",\"recording\":false}");
                };
                Prompt dialog=new Prompt.Builder(ui).setTitle("允许本次拍摄保存到本机？")
                    .setMessage("当前作品可在你点按时拍照或开始"+(videoAudio?"有声":"无声")+"录像。照片和视频保存到"+
                        (android.os.Build.VERSION.SDK_INT>=29?"相册":"伊布的应用专属文件夹")+
                        "。离开页面后关闭授权。")
                    .setOnCancelListener(d->cancel.run())
                    .setNegativeButton("取消",(d,w)->cancel.run()).setPositiveButton("允许本次",(d,w)->{
                        if(generation!=current || !active() || camera==null)return;
                        allowSave=true;
                        camera.command(action,options);
                    }).show();
                MiniService.protect(dialog);
                dialog.getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
            }
        }
    }

    private void state(JSONObject packet) {
        String event=packet.optString("event");
        recording=packet.optBoolean("recording");
        if(finder!=null && "ready".equals(event))finder.image(packet.optInt("width"),packet.optInt("height"));
        if("saved".equals(event) || "error".equals(event))toast(packet.optString("message"));
        program.event('F',packet.toString());
        update();
    }

    private void startCamera() {
        if(camera!=null)camera.stop();
        if(finder!=null)finder.close();
        finder=null;
        long session=++generation;
        camera=new CodeCamera(ui,json->{
            if(camera==null || generation!=session || !foreground)return;
            if(vision && json.contains("\"visionError\"")) {
                vision=false;
                camera.setVision(false);
                toast("视觉识别暂不可用，保留相机画面");
                update();
            }
            program.camera(json);
        },failure->{
            if(generation!=session)return;
            stopCamera();
            update();
            toast(failure);
        });
        camera.videoAudio=videoAudio;
        camera.setVision(vision);
        camera.configure(requestedId,viewport,samples,this::state);
        camera.demand=program::canProcessFrame;
        if(viewport==null)launchCamera(null);
        else {
            program.showFinder();
            finder=new NativeFinder(program,t->{
                if(generation==session && active())launchCamera(t);
            },()->{
                if(generation==session) { stopCamera();update(); }
            });
            finder.bounds(viewport);
        }
    }

    private void launchCamera(android.graphics.SurfaceTexture texture) {
        try { camera.start(front,texture); }
        catch(RuntimeException blocked) { stopCamera(); update(); toast("相机启动失败，请检查权限或占用情况"); }
    }

    private long generation;
    private void stopCamera() {
        generation++;
        if(finder!=null)finder.close();
        finder=null;
        recording=allowSave=videoAudio=false;
        if (camera != null) {
            camera.stop();
            camera = null;
            program.camera(null);
            program.event('F',"{\"event\":\"off\",\"recording\":false}");
        }
        vision = false;
    }

    private void release() {
        stopCamera();
        feed.stop();
        frame.clear();
        if (!enabled.isEmpty()) program.sensors(frame.json());
        enabled.clear();
        update();
    }

    void hasOutput() {
        if (!hasOutput) { hasOutput=true; update(); }
    }

    private void update() {
        shutter.setText(recording?"结束录像":hasOutput?"拍原片":"高清拍照");
        shutter.setVisibility(camera==null?View.GONE:View.VISIBLE);
        String reason = camera == null ? "" : (front ? "前摄" : "后摄") + (recording ? videoAudio ? " · 录像收音中" : " · 录像中" : vision ? " · 视觉识别" : "");
        if (!enabled.isEmpty()) reason += (reason.isEmpty() ? "" : " + ") + (enabled.size() > 2 ?
                enabled.size() + " 项感应" : Signal.names(enabled));
        info.setText(ui.getString(R.string.code_stop_inputs, reason));
        info.setVisibility(reason.isEmpty() ? View.GONE : View.VISIBLE);
    }

    EnumSet<Signal> floatingSensors() {
        EnumSet<Signal> ordinary = enabled.clone();
        ordinary.removeIf(Signal::sensitive);
        return ordinary;
    }

    private void toast(String text) { Toast.makeText(ui, text, Toast.LENGTH_LONG).show(); }
}
