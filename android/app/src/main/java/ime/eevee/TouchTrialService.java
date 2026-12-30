package ime.eevee;

import android.app.KeyguardManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.ServiceConnection;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.graphics.SurfaceTexture;
import android.graphics.Point;
import android.graphics.drawable.GradientDrawable;
import android.hardware.display.DisplayManager;
import android.hardware.input.InputManager;
import android.os.Binder;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.Display;
import android.view.Gravity;
import android.view.Surface;
import android.view.TextureView;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.view.WindowManager.LayoutParams;
import android.widget.FrameLayout;
import android.widget.TextView;

import rikka.shizuku.Shizuku;

/** Explicit one-minute demonstration, independent of wallpaper and task history. */
public final class TouchTrialService extends Service implements ServiceConnection, TextureView.SurfaceTextureListener {
    private static final String CHANNEL = "touch_trial", BEGIN = "ice.begin", STOP = "ice.stop";
    private static final int NOTICE = 144;
    private static boolean active;
    private static String message = "";
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final IBinder lifetime = new Binder();
    private final Runnable check = this::checkTrial;
    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) { finish("已息屏，试用结束"); }
    };
    private Shizuku.UserServiceArgs args;
    private IIceTrial renderer;
    private WindowManager manager;
    private TextureView view;
    private FrameLayout root;
    private TextView badge;
    private boolean listening, attached, ended;
    private long started;
    private int rotation;

    static boolean running() { return active; }
    static String status() { return message; }

    static void start(Context context) {
        if (active) return;
        context.startForegroundService(new Intent(context, TouchTrialService.class).setAction(BEGIN));
        active = true;
        message = "正在连接独立绘图进程…";
    }

    static void stop(Context context) {
        if (active) context.stopService(new Intent(context, TouchTrialService.class));
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent, int flags, int id) {
        if (intent == null || !BEGIN.equals(intent.getAction())) {
            finish("试用已停止");
            return START_NOT_STICKY;
        }
        if (started != 0 || ended) return START_NOT_STICKY;
        active = true;
        started = SystemClock.elapsedRealtime();
        try {
            NotificationManager notices = getSystemService(NotificationManager.class);
            notices.createNotificationChannel(new NotificationChannel(CHANNEL, "全局跟手试用", NotificationManager.IMPORTANCE_LOW));
            int immutable = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
            PendingIntent back = PendingIntent.getActivity(this, NOTICE, new Intent(this, TouchTrialActivity.class), immutable);
            PendingIntent stop = PendingIntent.getService(this, NOTICE,
                    new Intent(this, TouchTrialService.class).setAction(STOP), immutable);
            Notification.Builder builder = new Notification.Builder(this, CHANNEL)
                    .setSmallIcon(R.drawable.effect_notice).setContentTitle("全局跟手 · 冰纹试用")
                    .setContentText("正在绘制触点，60 秒后结束。请避开密码与支付界面。")
                    .setContentIntent(back).setOngoing(true).setOnlyAlertOnce(true)
                    .setUsesChronometer(true).setChronometerCountDown(true).setWhen(System.currentTimeMillis() + 60000)
                    .addAction(new Notification.Action.Builder(null, "立即停止", stop).build());
            if (Build.VERSION.SDK_INT >= 31) builder.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
            if (Build.VERSION.SDK_INT >= 34) startForeground(NOTICE, builder.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            else startForeground(NOTICE, builder.build());
            if (!allowed()) { finish("请检查 Shizuku、悬浮窗和通知权限，再重新试用"); return START_NOT_STICKY; }
            IntentFilter off = new IntentFilter(Intent.ACTION_SCREEN_OFF);
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, off, RECEIVER_NOT_EXPORTED);
            else registerReceiver(screen, off);
            listening = true;
            args = new Shizuku.UserServiceArgs(new ComponentName(this, IceRenderer.class))
                    .tag("ice_trial").processNameSuffix("ice_trial").version(17).daemon(false);
            Shizuku.bindUserService(args, this);
            handler.post(check);
        } catch (RuntimeException unavailable) {
            finish("无法启动绘图进程，请检查 Shizuku 是否以无线调试方式运行");
        }
        return START_NOT_STICKY;
    }

    private boolean allowed() {
        NotificationManager notices = getSystemService(NotificationManager.class);
        NotificationChannel channel = notices.getNotificationChannel(CHANNEL);
        return !TaskSession.hasOverlay() && getSystemService(PowerManager.class).isInteractive()
                && !getSystemService(KeyguardManager.class).isKeyguardLocked()
                && Settings.canDrawOverlays(this) && notices.areNotificationsEnabled()
                && channel != null && channel.getImportance() != NotificationManager.IMPORTANCE_NONE
                && Shizuku.pingBinder() && Shizuku.getVersion() >= 13 && Shizuku.getUid() == 2000
                && Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED;
    }

    static LayoutParams window(float limit) {
        if (!(limit > 0)) throw new IllegalArgumentException("No touch-through window");
        LayoutParams p = OverlayService.windowParams(limit, false);
        p.flags |= LayoutParams.FLAG_HARDWARE_ACCELERATED;
        p.alpha = Math.min(.65f, limit);
        p.setTitle("EEVEE ice trial");
        return p;
    }

    @Override public void onServiceConnected(ComponentName name, IBinder service) {
        if (ended || renderer != null) return;
        renderer = IIceTrial.Stub.asInterface(service);
        try {
            if (!allowed()) { finish("试用已停止，请检查权限"); return; }
            Context ui = this;
            if (Build.VERSION.SDK_INT >= 30) {
                Display display = getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
                ui = createDisplayContext(display).createWindowContext(LayoutParams.TYPE_APPLICATION_OVERLAY, null);
            }
            float limit = Build.VERSION.SDK_INT >= 31
                    ? getSystemService(InputManager.class).getMaximumObscuringOpacityForTouch() : 1;
            manager = ui.getSystemService(WindowManager.class);
            root = new FrameLayout(ui);
            // A SurfaceView creates a separate input-occluding child layer. Composite
            // into the one non-touchable window, including the countdown.
            view = new TextureView(ui);
            root.setImportantForAccessibility(TextureView.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
            view.setOpaque(false);
            view.setSurfaceTextureListener(this);
            root.addView(view, -1, -1);
            // UserService has no framework font setup. The visible host owns the countdown.
            int pad = Math.round(6 * ui.getResources().getDisplayMetrics().density);
            badge = new TextView(ui);
            badge.setTextColor(0xffffffff);
            badge.setTextSize(12);
            badge.setPadding(2 * pad, pad, 2 * pad, pad);
            GradientDrawable chip = new GradientDrawable();
            chip.setColor(0xf0212b49);
            chip.setCornerRadius(4 * pad);
            badge.setBackground(chip);
            FrameLayout.LayoutParams pos = new FrameLayout.LayoutParams(-2, -2, Gravity.TOP | Gravity.END);
            pos.setMargins(pad, pad, pad, pad);
            root.addView(badge, pos);
            manager.addView(root, window(limit));
        } catch (RuntimeException failed) { finish("设备不允许显示可穿透的悬浮窗，试用已停止"); }
    }

    @Override public void onServiceDisconnected(ComponentName name) {
        finish("Shizuku 绘图进程已断开，试用已停止");
    }

    @Override public void onSurfaceTextureUpdated(SurfaceTexture texture) { }

    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture texture, int width, int height) {
        handler.post(() -> finish("屏幕尺寸已变化，请重新试用"));
    }

    @SuppressWarnings("deprecation")
    @Override public void onSurfaceTextureAvailable(SurfaceTexture texture, int w, int h) {
        if (ended) return;
        if (attached) { handler.post(() -> finish("屏幕尺寸已变化，请重新试用")); return; }
        Surface destination = new Surface(texture);
        try {
            Point size = new Point();
            int[] origin = new int[2];
            Display display = view.getDisplay();
            display.getRealSize(size);
            rotation = display.getRotation();
            view.getLocationOnScreen(origin);
            int state = renderer.attach(destination, lifetime, size.x, size.y, rotation, origin[0], origin[1]);
            if (state != 0) {
                handler.post(() -> finish(problem(state)));
                return;
            }
            attached = true;
            handler.removeCallbacks(check);
            handler.post(check);
        } catch (Exception failed) { handler.post(() -> finish("绘图服务连接失败，请检查 Shizuku")); }
        finally { destination.release(); }
    }

    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture texture) {
        if (!ended) handler.post(() -> finish("悬浮窗不可用，已结束试用"));
        return true;
    }

    static String problem(int state) {
        return switch (state) {
            case 2 -> "此系统未向无线调试开放兼容的触摸屏。无法精准跟手，已停止。";
            case 3 -> "系统无法提供当前触点状态，已停止试用。";
            case 4 -> "独立绘图组件加载失败，请检查安装包和设备架构。";
            case 5 -> "绘图表面不可用，已停止试用。";
            default -> "无法验证独立绘图进程，请重新启动无线调试版 Shizuku。";
        };
    }

    private void checkTrial() {
        if (ended) return;
        long elapsed = SystemClock.elapsedRealtime() - started;
        try {
            if (elapsed >= 60000) { finish("60 秒试用结束，已关闭悬浮窗"); return; }
            if (!allowed()) { finish("授权或屏幕状态已变化，试用已停止"); return; }
            if (!attached) {
                if (elapsed > 8500) { finish("独立进程启动超时，请检查 Shizuku"); return; }
            } else {
                if (view.getDisplay() == null || rotation != view.getDisplay().getRotation()) {
                    finish("屏幕方向已变化，请重新试用"); return;
                }
                WindowInsets insets = view.getRootWindowInsets();
                boolean ime = Build.VERSION.SDK_INT >= 30 && insets != null && insets.isVisible(WindowInsets.Type.ime());
                String label = ime ? "冰纹已暂停" : "冰纹试用  " + (60 - elapsed / 1000) + " 秒";
                if (!label.contentEquals(badge.getText())) badge.setText(label);
                int code = renderer.heartbeat(ime);
                if (code != 0) { finish(problem(code)); return; }
                message = (ime ? "键盘可见，已暂停" : "请回主屏或时钟里拖动手指") + " · 剩余 " + (60 - elapsed / 1000) + " 秒";
            }
            handler.postDelayed(check, Math.min(400, 60000 - elapsed));
        } catch (Exception lost) { finish("连接已断开，试用已停止"); }
    }

    private void finish(String why) {
        if (ended) return;
        ended = true;
        message = why;
        stopSelf();
    }

    @Override public void onDestroy() {
        if (!ended) message = "试用已停止";
        ended = true;
        active = false;
        handler.removeCallbacksAndMessages(null);
        if (listening) unregisterReceiver(screen);
        if (view != null) {
            view.setSurfaceTextureListener(null);
            try { manager.removeViewImmediate(root); } catch (RuntimeException ignored) { }
        }
        if (renderer != null) {
            try { renderer.destroy(); } catch (Exception ignored) { }
        }
        if (args != null) {
            try { Shizuku.unbindUserService(args, this, true); } catch (RuntimeException ignored) { }
        }
        stopForeground(STOP_FOREGROUND_REMOVE);
        super.onDestroy();
    }
}
