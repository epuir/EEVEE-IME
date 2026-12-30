package ime.eevee;

import android.app.AlertDialog;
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

import java.util.ArrayList;
import java.util.EnumSet;
import java.util.List;

/** Permission requests can pause the activity. Only a pending, explicitly approved selection may resume. */
final class CodeDevices {
    private static final int GRANT = 6071;
    private final Page ui;
    private final CodeView program;
    private final TextView info;
    private final SensorFrame frame = new SensorFrame();
    private final SensorFeed feed;
    private final EnumSet<Signal> enabled = EnumSet.noneOf(Signal.class);
    private CodeCamera camera;
    private boolean front, vision, foreground, dirty, permissionReady;
    private int requestedLens;
    private boolean requestedVision;
    private EnumSet<Signal> requested;

    CodeDevices(Page page, CodeView view, TextView status) {
        ui = page;
        program = view;
        info = status;
        feed = new SensorFeed(view, (signal, values) -> {
            if (!enabled.contains(signal)) return;
            frame.sample(signal, values);
            if (dirty) return;
            dirty = true;
            program.postDelayed(this::flush, 40);
        });
        info.setOnClickListener(v -> stop());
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
        ui.add(panel, ui.text("只给当前程序使用，离开前台即关闭。程序能处理所选数据，也能写入自己的本机存储。仅向可信代码开放。", 13, ui.MUTED, false), 6);
        EnumSet<Signal> suggested = Signal.requested(source);
        suggested.addAll(enabled);
        boolean cameraFirst = camera != null || source.contains("onCamera") || suggested.contains(Signal.CAMERA);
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
        recognize.setEnabled(!items[0].isChecked());
        lenses.setOnCheckedChangeListener((r,i) -> recognize.setEnabled(i != items[0].getId()));
        ui.add(cameraPanel, ui.text("开启镜头会把实时画面交给作品。识别在本机运行，开启后功耗会增加。", 12, ui.MUTED, false), 2);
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
        ScrollView wrap = new ScrollView(ui);
        wrap.addView(panel);
        AlertDialog d = new AlertDialog.Builder(ui).setTitle("本次运行使用的设备").setView(wrap)
                .setNegativeButton("取消", null).setNeutralButton("全部关闭", (a,w) -> stop())
                .setPositiveButton("应用选择", (a,w) -> {
                    EnumSet<Signal> keep = EnumSet.noneOf(Signal.class);
                    int index = 0;
                    for (Signal signal : Signal.values())
                        if (signal != Signal.CAMERA && fields.get(index++).isChecked()) keep.add(signal);
                    request(keep, items[1].isChecked() ? 1 : items[2].isChecked() ? 2 : 0, recognize.isChecked());
                }).show();
        MiniService.protect(d);
        d.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void request(EnumSet<Signal> selection, int lens, boolean recognize) {
        stop();
        requested = selection;
        requestedLens = lens;
        requestedVision = recognize;
        List<String> missing = new ArrayList<>();
        if (lens != 0 && !Signal.CAMERA.granted(ui)) missing.add(Signal.CAMERA.permission);
        for (Signal s : selection) if (!s.granted(ui)) java.util.Collections.addAll(missing, s.permissions());
        if (missing.isEmpty()) {
            permissionReady = true;
            apply();
        } else {
            try { ui.requestPermissions(missing.toArray(new String[0]), GRANT); }
            catch (RuntimeException denied) { stop(); toast("无法申请权限，请检查系统设置"); }
        }
    }

    void granted(int code) {
        if (code != GRANT || requested == null) return;
        permissionReady = true;
        apply();
    }

    void resume() { foreground = true; apply(); }
    void pause() { foreground = false; release(); }

    void stop() {
        requested = null;
        permissionReady = false;
        release();
    }

    private void apply() {
        if (!foreground || requested == null || !permissionReady) return;
        EnumSet<Signal> selection = requested;
        requested = null;
        permissionReady = false;
        if (!program.ready() || ui.isFinishing() || !ui.getSystemService(PowerManager.class).isInteractive()
                || ui.getSystemService(KeyguardManager.class).isKeyguardLocked()) return;
        for (Signal s : selection) if (s.granted(ui)) enabled.add(s);
        if (selection.size() != enabled.size()) toast("部分传感器未获授权，已跳过");
        feed.start(enabled);
        if (requestedLens != 0 && Signal.CAMERA.granted(ui)) {
            front = requestedLens == 2;
            vision = requestedVision;
            long session = ++generation;
            camera = new CodeCamera(ui, json -> {
                if (camera != null && generation == session && foreground) {
                    if (vision && json.contains("\"visionError\"")) {
                        vision = false;
                        camera.setVision(false);
                        toast("视觉识别暂不可用，保留相机画面");
                        update();
                    }
                    program.camera(json);
                }
            }, failure -> {
                if (generation != session) return;
                stopCamera();
                update();
                toast(failure);
            });
            camera.setVision(vision);
            try { camera.start(front); }
            catch (RuntimeException blocked) { stopCamera(); toast("相机启动失败，请检查权限或占用情况"); }
        } else if (requestedLens != 0) toast("相机权限未开启");
        update();
    }

    private long generation;
    private void stopCamera() {
        generation++;
        if (camera != null) {
            camera.stop();
            camera = null;
            program.camera(null);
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

    private void update() {
        String reason = camera == null ? "" : (front ? "前摄" : "后摄") + (vision ? " · 视觉识别" : "");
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
