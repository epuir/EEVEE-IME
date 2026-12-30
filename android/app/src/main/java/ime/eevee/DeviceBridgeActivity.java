package ime.eevee;

import android.app.Activity;
import android.app.Application;
import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.text.InputFilter;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.WindowManager;
import android.view.inputmethod.EditorInfo;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import java.io.IOException;
import java.util.concurrent.Executor;

/** Foreground-only controls for a paired local device. Incoming actions are suggestions, never commands. */
public final class DeviceBridgeActivity extends Page {
    private static final String ACTION = "device_action";
    private static final Executor IO = DeviceBridge.OPERATIONS;
    private static final Handler UI = new Handler(Looper.getMainLooper());

    static void open(Activity activity, DeviceAction action) {
        Intent intent = new Intent(activity, DeviceBridgeActivity.class);
        if (action != null) intent.putExtra(ACTION, action.name());
        activity.startActivity(intent);
    }

    private interface Operation { String run(Context app) throws IOException; }

    // Retain ports and pending work across rotation. No pairing code is placed in this object or a Bundle.
    private static final class Session {
        DeviceBridgeActivity host;
        DeviceAction requested;
        boolean paired, connected, pairingAgain, checking;
        String pairingPort = "", connectPort = "", busy = "", result = "";
        volatile int generation;

        void run(String label, Operation operation) {
            if (host == null || !busy.isEmpty()) return;
            Context app = host.getApplicationContext();
            int ticket = ++generation;
            busy = label;
            result = "";
            host.hideKeyboard();
            host.render();
            IO.execute(() -> {
                if (generation != ticket) return;
                String report;
                boolean known = false, live = false;
                int port = 0;
                try {
                    try {
                        report = operation.run(app);
                    } catch (IOException error) {
                        report = error.getMessage() == null ? "操作未完成，请重试。" : error.getMessage();
                    }
                    known = DeviceBridge.paired(app);
                    live = DeviceBridge.connected();
                    port = DeviceBridge.lastPort(app);
                } catch (RuntimeException problem) {
                    report = "本机调试暂时不可用，请检查无线调试和配对状态。";
                }
                finish(ticket, report, known, live, port);
            });
        }

        private void finish(int ticket, String report, boolean known, boolean live, int port) {
            UI.post(() -> {
                if (DeviceBridge.needsRestart() && host != null) {
                    host.closeBridge(report);
                    return;
                }
                if (ticket != generation) return;
                paired = known;
                connected = live;
                if (!known) connectPort = "";
                else if (connectPort.isEmpty() && port > 0) connectPort = Integer.toString(port);
                busy = "";
                result = report;
                if (host != null) host.render();
            });
        }

        void leave() {
            generation++;
            if (connected || !busy.isEmpty()) {
                result = "已离开调试页。请核对本机状态，按需重新连接。";
                IO.execute(DeviceBridge::disconnect);
            }
            busy = "";
            connected = false;
        }
    }

    private Session session;
    private EditText pairingPort, code, connectPort;
    private AlertDialog confirmation;

    private void closeBridge(String report) {
        Toast.makeText(getApplicationContext(), report, Toast.LENGTH_LONG).show();
        finish();
    }

    @Override protected void onDestroy() {
        super.onDestroy();
        if (isFinishing()) retireIfNeeded(getApplicationContext());
    }

    private static void retireIfNeeded(Context app) {
        // Discard libadb's process-wide TLS cache without restarting the keyboard or the main app.
        if (DeviceBridge.needsRestart() && Build.VERSION.SDK_INT >= 30
                && (app.getPackageName() + ":device_bridge").equals(Application.getProcessName())) {
            android.os.Process.killProcess(android.os.Process.myPid());
        }
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        setup();
        if (Build.VERSION.SDK_INT < 30) {
            header("本机 ADB");
            add(page, text("无线调试需要 Android 11 或更高版本。普通脚本和特效仍可使用。", 15, INK, false), 16);
            return;
        }
        if (getLastNonConfigurationInstance() instanceof Session saved) {
            session = saved;
        } else {
            session = new Session();
            String name = getIntent().getStringExtra(ACTION);
            for (DeviceAction action : DeviceAction.values()) {
                if (action.name().equals(name)) session.requested = action;
            }
        }
    }

    @Override protected void onStart() {
        super.onStart();
        if (session == null) return;
        if (DeviceBridge.needsRestart()) {
            closeBridge("请重新打开本机 ADB。");
            return;
        }
        session.host = this;
        if (session.busy.isEmpty() && !session.connected) {
            String previous = session.result;
            session.run("正在检查配对状态…", app -> previous);
        } else render();
        UI.postDelayed(poll, 3000);
    }

    @Override public Object onRetainNonConfigurationInstance() { return session; }

    @Override protected void onStop() {
        UI.removeCallbacks(poll);
        if (confirmation != null) confirmation.dismiss();
        if (session != null) {
            rememberPorts();
            session.host = null;
            if (!isChangingConfigurations()) session.leave();
            if (isFinishing()) {
                Context app = getApplicationContext();
                IO.execute(() -> UI.post(() -> retireIfNeeded(app)));
            }
        }
        super.onStop();
    }

    private final Runnable poll = new Runnable() {
        @Override public void run() {
            Session s = session;
            if (s.connected && s.busy.isEmpty() && !s.checking) {
                s.checking = true;
                int ticket = s.generation;
                IO.execute(() -> {
                    boolean online;
                    try { online = DeviceBridge.connected(); }
                    catch (RuntimeException unavailable) { online = false; }
                    boolean lost = !online;
                    UI.post(() -> {
                        s.checking = false;
                        if (lost && s.generation == ticket && s.host != null) {
                            if (s.host.confirmation != null) s.host.confirmation.dismiss();
                            s.connected = false;
                            s.result = "连接已断开，请核对「无线调试」首页的连接端口。";
                            s.host.render();
                        }
                    });
                });
            }
            UI.postDelayed(this, 3000);
        }
    };

    private void rememberPorts() {
        if (pairingPort != null) session.pairingPort = pairingPort.getText().toString();
        if (connectPort != null) session.connectPort = connectPort.getText().toString();
        if (code != null) code.getText().clear();
        pairingPort = code = connectPort = null;
    }

    private void hideKeyboard() {
        if (page.getWindowToken() != null) getSystemService(InputMethodManager.class).hideSoftInputFromWindow(page.getWindowToken(), 0);
        page.requestFocus();
    }

    private void render() {
        rememberPorts();
        page.removeAllViews();
        scroll.scrollTo(0, 0);
        LinearLayout title = header("本机 ADB");
        boolean waiting = !session.busy.isEmpty();
        if (!waiting && !session.connected) {
            title.addView(button("开发者选项", CLAY, WASH, v -> settings()));
        }
        LinearLayout top = section();
        top.setBackground(round(SAND, 14));
        LinearLayout line = row();
        String status = session.connected ? "已连接本机" : session.paired ? "已配对 · 待连接" : "首次配对";
        TextView label = text(waiting ? session.busy : status, 17, CLAY, true);
        label.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        flex(line, label, 0);
        if (!waiting && session.connected) {
            line.addView(button("断开", CLAY, CARD, v -> session.run("正在断开…", app -> {
                DeviceBridge.disconnect();
                return "已断开，配对凭据保留在本机。";
            })));
        }
        top.addView(line);
        if (!session.result.isEmpty()) {
            TextView result = text(session.result, 15, INK, true);
            result.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
            add(top, result, 6);
        }
        if (waiting) return;
        if (session.connected) {
            add(top, text("离开此页自动断开。经你开启后，桌面导入、持续同步和 ADB 增强调色可按需连接本机。", 13, MUTED, false), 5);
            if (getIntent().getBooleanExtra("fromFilters", false))
                add(page, button("返回滤镜中心", CLAY, WASH, v -> finish()), 8);
            if (session.requested != null) {
                add(page, text("待操作", 16, CLAY, true), 14);
                action(session.requested);
            }
            add(page, text("设备工具", 16, INK, true), 14);
            for (DeviceAction item : DeviceAction.values()) {
                if (item != session.requested) action(item);
            }
        } else {
            if (session.requested != null) add(top, text("连接后可选择「" + session.requested.title + "」", 14, INK, false), 6);
            else if (session.result.isEmpty()) add(top, text("查看电池、内存、存储和屏幕信息，或在确认后调整自动息屏时长。", 14, INK, false), 6);
            if (!session.paired || session.pairingAgain) pairForm();
            else connectForm();
            add(page, text("仅连接这台手机，无需 Shizuku。配对将授予本机调试权限，伊布只提供指定工具，AI 和脚本无法直接执行调试命令。", 13, MUTED, false), 12);
            if (session.paired) {
                LinearLayout controls = row();
                flex(controls, button(session.pairingAgain ? "返回连接" : "重新配对", CLAY, WASH, v -> {
                    session.pairingAgain = !session.pairingAgain;
                    session.result = "";
                    hideKeyboard();
                    render();
                }), 0);
                flex(controls, button("清除配对凭据", CLAY, WASH, v -> forget()), 8);
                add(page, controls, 12);
            }
            add(page, text("配对组件 spake2-android、spake2-c 采用 LGPLv3。许可与源码链接见 APK 内 assets/licenses/adb/NOTICE.txt。", 12, MUTED, false), 12);
        }
    }

    private LinearLayout section() {
        LinearLayout box = column();
        card(box);
        box.setPadding(dp(14), dp(12), dp(14), dp(12));
        add(page, box, 12);
        return box;
    }

    private void settings() {
        try {
            startActivity(new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS));
        } catch (RuntimeException missing) {
            Toast.makeText(this, "请在系统设置里搜索「开发者选项」，找到「无线调试」。", Toast.LENGTH_LONG).show();
        }
    }

    private EditText digits(String name, String value, boolean secret, int action) {
        EditText field = editor(name, 1, 1, false);
        field.setSingleLine();
        field.setInputType(InputType.TYPE_CLASS_NUMBER | (secret ? InputType.TYPE_NUMBER_VARIATION_PASSWORD : 0));
        field.setImeOptions(EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING | EditorInfo.IME_FLAG_NO_EXTRACT_UI
                | EditorInfo.IME_FLAG_NO_FULLSCREEN | action);
        field.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        field.setFilters(new InputFilter[]{new InputFilter.LengthFilter(secret ? 6 : 5)});
        field.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        if (Build.VERSION.SDK_INT >= 30) field.setImportantForContentCapture(View.IMPORTANT_FOR_CONTENT_CAPTURE_NO);
        field.setSaveEnabled(false);
        field.setContentDescription(name);
        if (!secret) field.setText(value);
        return field;
    }

    private void pairForm() {
        LinearLayout form = section();
        add(form, text("1  输入配对信息", 16, INK, true), 0);
        add(form, text("连接可信 Wi-Fi，打开「开发者选项 → 无线调试」。建议让伊布与设置分屏，或用小窗显示伊布。", 14, MUTED, false), 6);
        add(form, text("点「使用配对码配对设备」，保持弹窗打开。只填写弹窗中 IP 地址最后一个冒号后的端口和 6 位配对码。", 14, INK, false), 8);
        LinearLayout fields = row();
        pairingPort = digits("配对端口", session.pairingPort, false, EditorInfo.IME_ACTION_NEXT);
        code = digits("6 位配对码", "", true, EditorInfo.IME_ACTION_DONE);
        flex(fields, pairingPort, 0);
        flex(fields, code, 8);
        add(form, fields, 12);
        Button pair = button("配对本机", ON_ACCENT, CLAY, v -> pair());
        pair.setFilterTouchesWhenObscured(true);
        add(form, pair, 10);
        add(form, text("配对码仅本次使用。成功后还要输入无线调试首页的连接端口。", 13, MUTED, false), 8);
    }

    private int port(EditText field) {
        String value = field.getText().toString();
        int parsed = value.matches("[0-9]{1,5}") ? Integer.parseInt(value) : 0;
        if (DeviceBridge.validPort(parsed)) return parsed;
        field.setError("请使用系统「无线调试」显示的动态端口");
        field.requestFocus();
        return 0;
    }

    private void pair() {
        int port = port(pairingPort);
        if (port == 0) return;
        String pin = code.getText().toString();
        if (!pin.matches("[0-9]{6}")) {
            code.setError("请填写 6 位数字");
            code.requestFocus();
            return;
        }
        session.pairingAgain = false;
        session.connectPort = "";
        session.run("正在配对…", app -> {
            DeviceBridge.pair(app, port, pin);
            return "配对成功。请使用无线调试首页的连接端口。";
        });
    }

    private void connectForm() {
        LinearLayout form = section();
        add(form, text("2  连接这台手机", 16, INK, true), 0);
        add(form, text("回到「无线调试」首页，找到「IP 地址和端口」，填写最后一个冒号后的数字。连接端口与配对端口不同，重启后可能变化。", 14, MUTED, false), 8);
        connectPort = digits("连接端口", session.connectPort, false, EditorInfo.IME_ACTION_DONE);
        add(form, connectPort, 12);
        Button connect = button("连接本机", ON_ACCENT, CLAY, v -> {
            int port = port(connectPort);
            if (port == 0) return;
            session.run("正在连接…", app -> {
                DeviceBridge.connect(app, port);
                return "连接成功，请选择一项操作。";
            });
        });
        connect.setFilterTouchesWhenObscured(true);
        add(form, connect, 10);
    }

    private void action(DeviceAction action) {
        LinearLayout line = row(), info = column();
        info.addView(text(action.title, 15, INK, true));
        add(info, text(action.description, 13, MUTED, false), 3);
        flex(line, info, 0);
        Button use = button(action.writes ? "设置" : "查看", CLAY, WASH, v -> {
            if (action.writes) confirm(action.title + "？", action.description, "确认修改", () -> execute(action));
            else execute(action);
        });
        use.setContentDescription(action.title);
        use.setFilterTouchesWhenObscured(true);
        line.addView(use);
        section().addView(line);
    }

    private void execute(DeviceAction action) {
        if (!session.connected) return;
        session.run("正在处理 · " + action.title, app -> DeviceBridge.execute(app, action));
    }

    private void forget() {
        String warning = ToneSettings.pending(this) ? "系统调色尚未恢复。建议先在滤镜中心恢复，清除后需重新配对才能还原。\n\n" : "";
        confirm("清除本机配对凭据？", warning + "伊布将删除保存的配对凭据。请同时到「无线调试 → 已配对的设备」中选择伊布并点「忘记」。之后使用需要重新配对。",
                "清除凭据", () -> {
                    session.pairingAgain = false;
                    session.run("正在清除…", app -> {
                        DeviceBridge.forget(app);
                        return "本机凭据已清除，请到系统无线调试列表中忘记伊布。";
                    });
                });
    }

    private void confirm(String title, String message, String positive, Runnable accept) {
        confirmation = new AlertDialog.Builder(this).setTitle(title).setMessage(message)
                .setNegativeButton("取消", null)
                .setPositiveButton(positive, (dialog, which) -> {
                    if (session.host == this && !isFinishing()) accept.run();
                }).show();
        confirmation.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }
}
