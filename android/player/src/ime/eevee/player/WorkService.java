package ime.eevee.player;

import android.app.*;
import android.content.*;
import android.os.*;
import android.provider.Settings;
import android.widget.Toast;

import org.json.JSONObject;
import ime.eevee.Automation;

/** Only native controls can start tasks. No boot receiver, scheduled restart or exported service. */
public final class WorkService extends Service {
    static final String FLOAT = "floating", RULE = "rule";
    private static final String STOP = "stop", RUNNING = "running", ALERTS = "reminders";
    private static final int TASK_ID = 51, REMINDER_ID = 52;
    private static final int FLAGS = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
    private static WorkService current;
    private static int visible;
    private final Handler main = new Handler(Looper.getMainLooper());
    private JSONObject features;
    private NotificationManager notifications;
    private Automation automation;
    private boolean floating, watching, foreground;
    private Panel panel;
    private AppOpsManager ops;
    private final AppOpsManager.OnOpChangedListener permission = (op, pkg) -> main.post(this::refresh);
    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent intent) {
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) detach();
            else refresh();
        }
    };

    static void visible(boolean shown) {
        visible = Math.max(0, visible + (shown ? 1 : -1));
        if (current != null) current.refresh();
    }

    static boolean active(String action) {
        return current != null && (FLOAT.equals(action) ? current.floating : current.automation != null);
    }

    static void stop(String action) {
        if (current == null) return;
        if (FLOAT.equals(action)) current.disableOverlay();
        else current.disableRule();
    }

    static void settingsChanged() {
        if (current != null && current.panel != null) current.panel.settingsChanged();
    }

    @Override public void onCreate() {
        super.onCreate();
        features = Player.features(this);
        current = this;
        notifications = getSystemService(NotificationManager.class);
        notifications.createNotificationChannel(new NotificationChannel(RUNNING, "运行控制", NotificationManager.IMPORTANCE_LOW));
        notifications.createNotificationChannel(new NotificationChannel(ALERTS, "自动化提醒", NotificationManager.IMPORTANCE_DEFAULT));
        ops = getSystemService(AppOpsManager.class);
        IntentFilter filter = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        filter.addAction(Intent.ACTION_SCREEN_ON);
        filter.addAction(Intent.ACTION_USER_PRESENT);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, filter, Context.RECEIVER_NOT_EXPORTED);
        else registerReceiver(screen, filter);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? null : intent.getAction();
        if (STOP.equals(action)) {
            shutdown();
            return START_NOT_STICKY;
        }
        try {
            if (!notifications.areNotificationsEnabled()
                    || notifications.getNotificationChannel(RUNNING).getImportance() == NotificationManager.IMPORTANCE_NONE)
                throw new IllegalStateException("运行通知已关闭");
            if (FLOAT.equals(action) && features.optBoolean("overlay") && Settings.canDrawOverlays(this)) {
                floating = true;
                if (!publish()) return START_NOT_STICKY;
                if (!watching) {
                    ops.startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW, getPackageName(), permission);
                    watching = true;
                }
                refresh();
                if (floating && visible > 0) hint("已开启，返回桌面查看悬浮窗");
            } else if (RULE.equals(action) && features.has("rule")) {
                if (automation == null) {
                    automation = new Automation(this, features.optJSONObject("rule"), this::remind, () -> main.post(() -> {
                        if (current == this) {
                            hint("自动化已停止，请检查设备和通知权限");
                            disableRule();
                        }
                    }));
                    if (!publish()) return START_NOT_STICKY;
                    automation.start();
                    hint("自动化已开启，可从通知栏停止");
                }
            } else if (!foreground) stopSelf();
        } catch (RuntimeException denied) {
            hint("无法启动，请检查通知、悬浮窗权限或设备支持情况");
            stop(action);
        }
        return START_NOT_STICKY;
    }

    private boolean publish() {
        if (!floating && automation == null) { shutdown(); return false; }
        String label = floating ? automation == null ? "悬浮窗运行中" : "悬浮窗和自动化运行中" : "自动化运行中";
        PendingIntent stop = PendingIntent.getService(this, 1, new Intent(this, WorkService.class).setAction(STOP), FLAGS);
        Notification notice = builder(RUNNING).setContentText(label).setOngoing(true).setOnlyAlertOnce(true)
                .addAction(new Notification.Action.Builder(android.R.drawable.ic_menu_close_clear_cancel,
                        automation != null && floating ? "全部停止" : "停止", stop).build()).build();
        try {
            if (!foreground) startForeground(TASK_ID, notice);
            else notifications.notify(TASK_ID, notice);
            foreground = true;
            return true;
        } catch (RuntimeException denied) {
            shutdown();
            hint("运行通知不可用，任务已停止");
            return false;
        }
    }

    private Notification.Builder builder(String channel) {
        PendingIntent open = PendingIntent.getActivity(this, 0,
                new Intent(this, Player.class).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP), FLAGS);
        return new Notification.Builder(this, channel).setContentIntent(open)
                .setSmallIcon(android.R.drawable.ic_menu_manage).setContentTitle(getApplicationInfo().loadLabel(getPackageManager()))
                .setVisibility(Notification.VISIBILITY_PRIVATE);
    }

    private void remind(String text) {
        if (!notifications.areNotificationsEnabled()
                || notifications.getNotificationChannel(ALERTS).getImportance() == NotificationManager.IMPORTANCE_NONE)
            throw new IllegalStateException("请允许自动化提醒");
        notifications.notify(REMINDER_ID, builder(ALERTS).setAutoCancel(true).setContentText(text)
                .setStyle(new Notification.BigTextStyle().bigText(text)).build());
    }

    private void refresh() {
        if (current != this || !floating) return;
        if (!Settings.canDrawOverlays(this)) { disableOverlay(); return; }
        if (visible > 0 || !getSystemService(PowerManager.class).isInteractive()
                || getSystemService(KeyguardManager.class).isKeyguardLocked()) {
            detach();
            return;
        }
        if (panel != null) return;
        try {
            panel = new Panel(this, features.optBoolean("wallpaper"), () -> main.post(() -> {
                if (current == this) disableOverlay();
            }));
            panel.show();
        } catch (RuntimeException failed) {
            hint("悬浮窗无法显示，请检查系统权限");
            disableOverlay();
        }
    }

    private void disableOverlay() {
        floating = false;
        detach();
        if (watching) { ops.stopWatchingMode(permission); watching = false; }
        publish();
    }

    private void disableRule() {
        if (automation != null) { automation.stop(); automation = null; }
        publish();
    }

    private void detach() {
        if (panel != null) { panel.close(); panel = null; }
    }

    private void shutdown() {
        floating = false;
        detach();
        if (automation != null) { automation.stop(); automation = null; }
        stopForeground(STOP_FOREGROUND_REMOVE);
        foreground = false;
        stopSelf();
    }

    @Override public void onConfigurationChanged(android.content.res.Configuration config) {
        super.onConfigurationChanged(config);
        if (panel != null) panel.resize();
    }

    private void hint(String text) { Toast.makeText(this, text, Toast.LENGTH_LONG).show(); }

    @Override public void onDestroy() {
        current = null;
        main.removeCallbacksAndMessages(null);
        unregisterReceiver(screen);
        if (watching) ops.stopWatchingMode(permission);
        if (automation != null) automation.stop();
        detach();
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) { return null; }
}
