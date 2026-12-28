package ime.eevee;

import android.app.AppOpsManager;
import android.app.KeyguardManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.ServiceInfo;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.input.InputManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.Display;
import android.view.MotionEvent;
import android.view.WindowManager;
import android.widget.Toast;

import ime.eevee.TaskBook.Entry;
import static android.view.WindowManager.LayoutParams;

/** A pass-through window. Optional outside-down feedback never reads position or key events. */
public final class OverlayService extends Service {
    private static final String CHANNEL = "desktop_effects";
    private static final String START = "ime.eevee.START_EFFECT";
    private static final String PAUSE = "ime.eevee.PAUSE_EFFECT";
    private static final String RESUME = "ime.eevee.RESUME_EFFECT";
    private static final String STOP = "ime.eevee.STOP_EFFECT";
    private static final int NOTICE = 135;
    private static final int FLAGS = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable refresh = this::sync;
    private final AppOpsManager.OnOpChangedListener permissionChanged = (op, name) -> main.post(refresh);
    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) detach();
            else sync();
        }
    };
    private WindowManager windows;
    private EffectView scene;
    private Entry displayed;
    private boolean foreground, destroyed, notifiedPause;

    static void launch(Context context, Entry effect) {
        context.startForegroundService(new Intent(context, OverlayService.class)
                .setAction(START).putExtra("task", effect.encode()));
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public void onCreate() {
        super.onCreate();
        NotificationChannel channel = new NotificationChannel(CHANNEL, "桌面特效", NotificationManager.IMPORTANCE_LOW);
        channel.setDescription("暂停、继续或关闭桌面特效");
        channel.setShowBadge(false);
        getSystemService(NotificationManager.class).createNotificationChannel(channel);
        IntentFilter events = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        events.addAction(Intent.ACTION_SCREEN_ON);
        events.addAction(Intent.ACTION_USER_PRESENT);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, events, RECEIVER_NOT_EXPORTED);
        else registerReceiver(screen, events);
        getSystemService(AppOpsManager.class).startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW,
                getPackageName(), permissionChanged);
        TaskSession.watch(refresh);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? null : intent.getAction();
        if (START.equals(action)) {
            Entry item = Entry.decode(intent.getStringExtra("task"));
            if (item == null || !item.visual() || !Settings.canDrawOverlays(this)) {
                fail("请先允许伊布显示在其他应用上层");
                return START_NOT_STICKY;
            }
            try {
                Notification notification = notification(item, false);
                if (Build.VERSION.SDK_INT >= 34) {
                    startForeground(NOTICE, notification, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
                } else startForeground(NOTICE, notification);
                foreground = true;
                notifiedPause = false;
            } catch (IllegalStateException | SecurityException failure) {
                fail("系统未允许后台运行，请在伊布内重试");
                return START_NOT_STICKY;
            }
            detach();
            TaskSession.play(this, item, true);
        } else if (!TaskSession.desktop || !foreground) {
            stopSelf();
        } else if (STOP.equals(action)) {
            TaskSession.closeEffect(this);
        } else if (PAUSE.equals(action) || RESUME.equals(action)) {
            TaskSession.pause(this, PAUSE.equals(action));
        }
        return START_NOT_STICKY;
    }

    private PendingIntent action(String action) {
        return PendingIntent.getService(this, 0, new Intent(this, OverlayService.class).setAction(action), FLAGS);
    }

    private Notification notification(Entry item, boolean paused) {
        Intent open = new Intent(this, TaskDetailActivity.class).putExtra("task", item.encode())
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        Notification.Builder builder = new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.effect_notice)
                .setContentTitle(item.title + (paused ? " · 已暂停" : " · 桌面特效"))
                .setContentText("点此调整特效。触摸操作由下方应用处理。")
                .setContentIntent(PendingIntent.getActivity(this, 0, open, FLAGS))
                .setCategory(Notification.CATEGORY_SERVICE)
                .setOnlyAlertOnce(true).setShowWhen(false).setOngoing(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .addAction(new Notification.Action.Builder(null, paused ? "继续" : "暂停",
                        action(paused ? RESUME : PAUSE)).build())
                .addAction(new Notification.Action.Builder(null, "关闭特效", action(STOP)).build());
        if (Build.VERSION.SDK_INT >= 31) builder.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
        return builder.build();
    }

    private void sync() {
        if (destroyed || !foreground) return;
        Entry item = TaskSession.effect;
        if (!TaskSession.desktop || item == null) {
            finishService();
            return;
        }
        if (!Settings.canDrawOverlays(this)) {
            fail("悬浮窗权限已关闭，桌面特效已停止");
            return;
        }
        if (notifiedPause != TaskSession.paused) {
            notifiedPause = TaskSession.paused;
            // Use the foreground notification also when the user has declined drawer notifications.
            startForeground(NOTICE, notification(item, notifiedPause));
        }
        if (TaskSession.paused || TaskSession.inApp() || TaskSession.showingWallpaper()
                || !getSystemService(PowerManager.class).isInteractive()
                || getSystemService(KeyguardManager.class).isKeyguardLocked()) {
            detach();
            return;
        }
        if (scene != null && displayed == item) return;
        detach();
        try {
            Context ui = this;
            if (Build.VERSION.SDK_INT >= 30) {
                Display display = getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
                if (display == null) { fail("没有可用的显示屏"); return; }
                ui = createDisplayContext(display).createWindowContext(LayoutParams.TYPE_APPLICATION_OVERLAY, null);
            }
            windows = ui.getSystemService(WindowManager.class);
            EffectView view = new EffectView(ui, item.sample, true);
            view.setIntensity(item.intensity);
            view.setWind(item.wind);
            view.setSpeed(item.speed);
            float threshold = Build.VERSION.SDK_INT >= 31
                    ? getSystemService(InputManager.class).getMaximumObscuringOpacityForTouch() : 1f;
            if (threshold <= 0) { fail("此设备不支持触摸穿透，请改用应用内运行"); return; }
            boolean feedback = EffectPrefs.taps(this);
            if (feedback) enableFeedback(view);
            windows.addView(view, windowParams(threshold, feedback));
            scene = view;
            displayed = item;
        } catch (WindowManager.BadTokenException | WindowManager.InvalidDisplayException | SecurityException
                 | IllegalArgumentException | IllegalStateException failure) {
            fail("无法显示桌面特效，请检查悬浮窗权限或改用应用内运行");
        }
    }

    // ACTION_OUTSIDE is only a non-positional cue. This window cannot own or perform clicks.
    @android.annotation.SuppressLint("ClickableViewAccessibility")
    private static void enableFeedback(EffectView view) {
        TapPulse pulse = new TapPulse();
        view.setOnTouchListener((v, event) -> {
            if (pulse.accept(event.getActionMasked(), SystemClock.uptimeMillis())) view.reactToTap();
            return false;
        });
    }

    static final class TapPulse {
        private long next;
        boolean accept(int action, long now) {
            if (action != MotionEvent.ACTION_OUTSIDE || now < next) return false;
            next = now + 160;
            return true;
        }
    }

    static LayoutParams windowParams(float threshold, boolean feedback) {
        // A single translucent, non-touchable window stays within Android's touch-through opacity limit.
        LayoutParams params = new LayoutParams(LayoutParams.MATCH_PARENT, LayoutParams.MATCH_PARENT,
                LayoutParams.TYPE_APPLICATION_OVERLAY,
                LayoutParams.FLAG_NOT_FOCUSABLE | LayoutParams.FLAG_NOT_TOUCHABLE,
                PixelFormat.TRANSLUCENT);
        if (feedback) params.flags |= LayoutParams.FLAG_NOT_TOUCH_MODAL | LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
        params.alpha = Math.min(.75f, threshold);
        params.setTitle("EEVEE desktop effect");
        return params;
    }

    private void detach() {
        if (scene == null) return;
        scene.setPaused(true);
        try { windows.removeViewImmediate(scene); }
        catch (IllegalArgumentException alreadyRemoved) { /* WindowManager revoked the window. */ }
        scene = null;
        displayed = null;
        windows = null;
    }

    private void fail(String reason) {
        Toast.makeText(this, reason, Toast.LENGTH_LONG).show();
        if (TaskSession.desktop) TaskSession.closeEffect(this);
        else finishService();
    }

    private void finishService() {
        detach();
        foreground = false;
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
    }

    @Override public void onDestroy() {
        destroyed = true;
        TaskSession.unwatch(refresh);
        getSystemService(AppOpsManager.class).stopWatchingMode(permissionChanged);
        unregisterReceiver(screen);
        main.removeCallbacksAndMessages(null);
        detach();
        if (TaskSession.desktop) TaskSession.closeEffect(this);
        super.onDestroy();
    }
}
