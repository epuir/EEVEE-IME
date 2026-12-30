package ime.eevee;

import android.Manifest;
import android.app.AlertDialog;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.text.TextUtils;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import rikka.shizuku.Shizuku;

/** Foreground consent and readiness checks for the fixed, time-limited ice effect. */
public final class TouchTrialActivity extends Page {
    private static final String MANAGER = "moe.shizuku.privileged.api";
    private static final String CHANNEL = "touch_trial";
    private static final int ACCESS = 201, NOTIFICATIONS = 202;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable stateChanged = this::refresh;
    private final Shizuku.OnBinderReceivedListener connected = this::refresh;
    private final Shizuku.OnBinderDeadListener disconnected = this::refresh;
    private final Shizuku.OnRequestPermissionResultListener result = (code, grant) -> {
        if (code != ACCESS) return;
        if (grant != PackageManager.PERMISSION_GRANTED) notice("未授权。可在 Shizuku 的「应用管理」里允许伊布输入法。");
        refresh();
    };

    private Button bridge, overlay, notification, action;
    private TextView hint, status;
    private LinearLayout help;
    private boolean ready, running;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        setup();
        header("全局跟手");
        LinearLayout intro = column();
        intro.setBackground(round(SAND, 16));
        intro.setPadding(dp(14), dp(12), dp(14), dp(14));
        TextView title = text("触点碎裂 · 60 秒", 18, CLAY, true);
        title.setCompoundDrawablesRelative(icon(R.drawable.task_crack, CLAY, 24), null, null, null);
        title.setCompoundDrawablePadding(dp(8));
        intro.addView(title);
        add(intro, text("保留原壁纸，在主屏和其他应用里单指拖动，测试冰纹能否跟手。仅支持内置冰纹，部分设备或应用可能不显示。", 14, INK, false), 6);
        add(page, intro, 14);

        LinearLayout heading = row();
        flex(heading, text("试用准备", 17, INK, true), 0);
        heading.addView(button("重新检测", CLAY, PAPER, v -> refresh()));
        add(page, heading, 10);
        LinearLayout checks = column();
        checks.setPadding(dp(12), dp(8), dp(12), dp(10));
        card(checks);
        bridge = checkRow(checks, "Shizuku", "无线调试连接");
        hint = text("", 13, MUTED, false);
        add(checks, hint, 4);
        help = row();
        flex(help, button("无线调试教程", CLAY, WASH, v -> website("guide/setup/")), 0);
        flex(help, button("官方下载", CLAY, WASH, v -> website("download/")), 8);
        add(checks, help, 8);
        overlay = checkRow(checks, "悬浮窗", "在其他应用上方绘制");
        notification = checkRow(checks, "通知", "随时停止试用");
        add(page, checks, 0);

        status = text("", 14, INK, true);
        add(page, status, 14);
        action = button("开始试用 60 秒", ON_ACCENT, CLAY, v -> {
            if (running) TouchTrialService.stop(this);
            else confirm();
            refresh();
        });
        add(page, action, 8);
        add(page, text("独立进程仅用当前触点绘制，不保存或传出坐标，不截屏。试用时请避开密码输入和支付操作。锁屏或点通知栏的停止按钮可提前结束。", 13, MUTED, false), 12);
    }

    private Button checkRow(LinearLayout box, String name, String description) {
        LinearLayout line = row();
        LinearLayout words = column();
        words.addView(text(name, 15, INK, true));
        words.addView(text(description, 13, MUTED, false));
        flex(line, words, 0);
        Button control = button("", CLAY, WASH, null);
        line.addView(control);
        add(box, line, box.getChildCount() == 0 ? 0 : 12);
        return control;
    }

    private void step(Button control, String label, Runnable next) {
        control.setText(label);
        control.setEnabled(!running && next != null);
        control.setOnClickListener(next == null ? null : v -> next.run());
        surface(control, next == null ? CARD : WASH, 12);
    }

    private boolean checkBridge() {
        help.setVisibility(View.VISIBLE);
        hint.setVisibility(View.VISIBLE);
        try {
            if (!Shizuku.pingBinder()) {
                if (getPackageManager().getLaunchIntentForPackage(MANAGER) == null) {
                    hint.setText(R.string.ice_install);
                    step(bridge, "未连接", null);
                } else {
                    hint.setText(R.string.ice_connect);
                    step(bridge, "打开管理器", this::manager);
                }
            } else if (Shizuku.getVersion() < 13) {
                hint.setText(R.string.ice_update);
                step(bridge, "去更新", () -> website("download/"));
            } else if (Shizuku.getUid() != 2000) {
                hint.setText(R.string.ice_wireless);
                step(bridge, "切换模式", this::manager);
            } else if (Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED) {
                hint.setVisibility(View.GONE);
                help.setVisibility(View.GONE);
                step(bridge, "已授权", null);
                return true;
            } else {
                help.setVisibility(View.GONE);
                if (Shizuku.shouldShowRequestPermissionRationale()) {
                    hint.setText(R.string.ice_grant);
                    step(bridge, "去管理", this::manager);
                } else {
                    hint.setText(R.string.ice_request);
                    step(bridge, "请求授权", this::askBridge);
                }
            }
        } catch (RuntimeException unavailable) {
            hint.setText(R.string.ice_disconnected);
            step(bridge, "打开管理器", this::manager);
        }
        return false;
    }

    private void askBridge() {
        try {
            if (Shizuku.pingBinder() && Shizuku.getUid() == 2000) Shizuku.requestPermission(ACCESS);
            else refresh();
        } catch (RuntimeException lost) {
            refresh();
            notice("未能请求授权，请检查 Shizuku 的运行状态");
        }
    }

    private void refresh() {
        if (isDestroyed() || isFinishing()) return;
        running = TouchTrialService.running();
        boolean connectedNow = checkBridge();
        boolean canDraw = Settings.canDrawOverlays(this);
        step(overlay, canDraw ? "已开启" : "去设置", canDraw ? null : this::allowOverlay);
        NotificationManager manager = getSystemService(NotificationManager.class);
        NotificationChannel channel = manager.getNotificationChannel(CHANNEL);
        boolean channelBlocked = channel != null && channel.getImportance() == NotificationManager.IMPORTANCE_NONE;
        boolean canNotify = manager.areNotificationsEnabled() && !channelBlocked;
        step(notification, canNotify ? "已开启" : "去开启", canNotify ? null : this::allowNotifications);

        ready = connectedNow && canDraw && canNotify && !TaskSession.hasOverlay();
        action.setEnabled(ready || running);
        action.setText(running ? "停止试用" : "开始试用 60 秒");
        action.setTextColor(action.isEnabled() ? ON_ACCENT : MUTED);
        surface(action, action.isEnabled() ? CLAY : SAND, 12);
        showStatus();
    }

    private void showStatus() {
        String message = TouchTrialService.status();
        if (running) {
            if (TextUtils.isEmpty(message)) message = "试用中，请回到主屏拖动手指";
        } else if (TaskSession.hasOverlay()) {
            message = "请先在通知栏关闭桌面特效和全局滤镜，避免多个悬浮窗重叠。";
        } else if (!ready && TextUtils.isEmpty(message)) {
            message = "请完成上方设置后再试用";
        } else if (TextUtils.isEmpty(message)) {
            message = "准备就绪，可开始测试设备兼容性";
        }
        if (!TextUtils.equals(message, status.getText())) status.setText(message);
    }

    private void confirm() {
        refresh();
        if (running || !ready) return;
        AlertDialog dialog = new AlertDialog.Builder(this).setTitle("开始 60 秒跟手试用？")
                .setMessage("独立绘图进程将通过 Shizuku 使用当前屏幕触点显示冰纹，包括其他应用上的触点。不会保存或传出坐标，也不截屏。\n\n请在桌面空白处或时钟等非敏感界面测试，避免输入密码或支付。锁屏、通知栏或本页都可停止。")
                .setNegativeButton("取消", null)
                .setPositiveButton("确认开始", (d, w) -> {
                    refresh();
                    if (running || !ready) return;
                    try {
                        TouchTrialService.start(this);
                    } catch (IllegalStateException | SecurityException failed) {
                        notice("未能启动，请检查授权并保持伊布在前台");
                    }
                    refresh();
                }).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private void manager() {
        Intent launch = getPackageManager().getLaunchIntentForPackage(MANAGER);
        if (launch == null || !open(launch)) notice("未找到 Shizuku，请先通过「官方下载」安装。");
    }

    private void website(String path) {
        if (!open(new Intent(Intent.ACTION_VIEW, Uri.parse("https://shizuku.rikka.app/zh-hans/" + path)))) {
            notice("请使用浏览器访问 shizuku.rikka.app");
        }
    }

    private void allowOverlay() {
        Intent settings = new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION);
        if (Build.VERSION.SDK_INT < 30) settings.setData(Uri.parse("package:" + getPackageName()));
        if (!open(settings)) notice("请在系统设置中允许伊布输入法显示悬浮窗");
        else if (Build.VERSION.SDK_INT >= 30) notice("在列表中找到「伊布输入法」并开启");
    }

    private void allowNotifications() {
        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
                && !getPreferences(MODE_PRIVATE).getBoolean("asked", false)) {
            getPreferences(MODE_PRIVATE).edit().putBoolean("asked", true).apply();
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATIONS);
            return;
        }
        if (getSystemService(NotificationManager.class).areNotificationsEnabled()
                && open(new Intent(Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS)
                .putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName()).putExtra(Settings.EXTRA_CHANNEL_ID, CHANNEL))) return;
        if (!open(new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS).putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName()))) {
            notice("请在系统设置中允许伊布输入法发送通知");
        }
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(request, permissions, grants);
        if (request == NOTIFICATIONS) refresh();
    }

    private boolean open(Intent intent) {
        try {
            startActivity(intent);
            return true;
        } catch (ActivityNotFoundException | SecurityException unavailable) {
            return false;
        }
    }

    private void notice(String text) {
        Toast.makeText(this, text, Toast.LENGTH_LONG).show();
    }

    // Poll only the local service state, never permissions or touch data.
    private final Runnable tick = new Runnable() {
        @Override public void run() {
            if (running != TouchTrialService.running()) refresh();
            else showStatus();
            main.postDelayed(this, 500);
        }
    };

    @Override protected void onStart() {
        super.onStart();
        TaskSession.watch(stateChanged);
        Shizuku.addBinderReceivedListener(connected);
        Shizuku.addBinderDeadListener(disconnected);
        Shizuku.addRequestPermissionResultListener(result);
    }

    @Override protected void onResume() {
        super.onResume();
        refresh();
        main.postDelayed(tick, 500);
    }

    @Override protected void onPause() {
        main.removeCallbacks(tick);
        super.onPause();
    }

    @Override protected void onStop() {
        Shizuku.removeRequestPermissionResultListener(result);
        Shizuku.removeBinderDeadListener(disconnected);
        Shizuku.removeBinderReceivedListener(connected);
        TaskSession.unwatch(stateChanged);
        super.onStop();
    }
}
