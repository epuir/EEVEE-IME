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
import android.graphics.Region;
import android.hardware.display.DisplayManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.view.Display;
import android.view.MotionEvent;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.Toast;
import android.widget.FrameLayout;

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
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) {
                ToneSession.sync(OverlayService.this, TaskSession.filters, null);
                detach();
            }
            else sync();
        }
    };
    private WindowManager windows;
    private EffectStage scene;
    private Entry displayed;
    private boolean foreground, destroyed;
    private static final String FILTER = "ime.eevee.START_FILTER";
    private FilterPlan trial;
    private final Runnable endTrial = () -> {
        if (trial != null && TaskSession.filters == trial) TaskSession.filters(null, false);
    };
    private SensorStream toneSensors;
    private SystemTone sensorTarget;
    private float effectAlpha, filterAlpha;
    private static final String STOP_FILTER = "ime.eevee.STOP_FILTER";
    private static final String RESTORE_TONE = "ime.eevee.RESTORE_TONE";
    private static final String RECOVER = "ime.eevee.RECOVER_OVERLAY";
    private static final long PERMISSION_GRACE_MS = 120_000L;
    private boolean restricted;
    private OverlayCheckpoint saved;
    private final Runnable expireRestriction = this::expireRestriction;
    private FrameLayout root;
    private ScreenFilterView tint;
    private FilterDesign shown;
    private int blur;
    private String notified;

    static void recover(Context context) {
        context.startForegroundService(new Intent(context, OverlayService.class).setAction(RECOVER));
    }

    static void launchFilter(Context context, FilterPlan plan, boolean trial) {
        context.startForegroundService(new Intent(context, OverlayService.class)
                .setAction(FILTER).putExtra("plan", plan.encode()).putExtra("trial", trial));
    }

    static void launch(Context context, Entry effect, int sensors) {
        context.startForegroundService(ProgramTransfer.put(context, new Intent(context, OverlayService.class)
                .setAction(START), "task", effect.encode()).putExtra("sensors", sensors));
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public void onCreate() {
        super.onCreate();
        NotificationChannel channel = new NotificationChannel(CHANNEL, "桌面特效和滤镜", NotificationManager.IMPORTANCE_LOW);
        channel.setDescription("暂停、继续或关闭桌面特效和全局滤镜");
        channel.setShowBadge(false);
        getSystemService(NotificationManager.class).createNotificationChannel(channel);
        IntentFilter events = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        events.addAction(Intent.ACTION_SCREEN_ON);
        events.addAction(Intent.ACTION_USER_PRESENT);
        events.addAction(Intent.ACTION_TIME_TICK);
        events.addAction(Intent.ACTION_TIME_CHANGED);
        events.addAction(Intent.ACTION_TIMEZONE_CHANGED);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, events, RECEIVER_NOT_EXPORTED);
        else registerReceiver(screen, events);
        getSystemService(AppOpsManager.class).startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW,
                getPackageName(), permissionChanged);
        TaskSession.watch(refresh);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        String action = intent == null ? null : intent.getAction();
        if (RECOVER.equals(action)) {
            if (foreground) return START_NOT_STICKY;
            OverlayCheckpoint last = OverlayCheckpoint.read(this);
            if (last == null || last.plan != null && last.plan.hasTone() && !EffectPrefs.enhanced(this)
                    || TaskSession.hasOverlay() || TaskSession.effect != null
                    || TouchTrialService.running() || !Settings.canDrawOverlays(this)) {
                Toast.makeText(this, "暂时无法恢复，请检查悬浮窗权限和当前任务", Toast.LENGTH_LONG).show();
                stopSelf();
                return START_NOT_STICKY;
            }
            if (updateNotice(last.effect, last.plan == null ? null : last.plan.now(),
                    last.effectPaused, last.filterPaused)) {
                TaskSession.recover(this, last);
                if (foreground) Toast.makeText(this, "已恢复上次的设置，返回桌面查看", Toast.LENGTH_SHORT).show();
            }
        } else if (START.equals(action) || FILTER.equals(action)) {
            if (TouchTrialService.running() || !Settings.canDrawOverlays(this)) {
                if (foreground) sync();
                else fail(TouchTrialService.running() ? "请先从通知栏停止全局跟手试用" : "请先允许伊布显示在其他应用上层");
                return START_NOT_STICKY;
            }
            boolean filter = FILTER.equals(action);
            Entry item = filter ? desktopEffect() : Entry.decode(ProgramTransfer.take(this, intent, "task"));
            FilterPlan plan = filter ? FilterPlan.decode(intent.getStringExtra("plan")) : TaskSession.filters;
            if (filter ? plan == null || plan.hasTone() && !EffectPrefs.enhanced(this) : item == null || !item.visual()) {
                Toast.makeText(this, "无法打开，请重新检查设计", Toast.LENGTH_LONG).show();
                if (!foreground) stopSelf();
                return START_NOT_STICKY;
            }
            if (filter && intent.getBooleanExtra("trial", false)) {
                if (TaskSession.hasOverlay() || plan.hasTone() || plan.alternate != null) {
                    Toast.makeText(this, "请先关闭正在运行的桌面效果，再试用图层", Toast.LENGTH_SHORT).show();
                    if (!foreground) stopSelf();
                    return START_NOT_STICKY;
                }
                trial = plan;
                main.postDelayed(endTrial, 10_000);
            } else if (filter) {
                clearTrial();
            }
            if (!updateNotice(item, plan == null ? null : plan.now(), filter && TaskSession.paused,
                    !filter && TaskSession.filtersPaused)) return START_NOT_STICKY;
            if (filter) TaskSession.filters(plan, false);
            else TaskSession.play(this, item, true, intent.getIntExtra("sensors", 0));
        } else if (!TaskSession.hasOverlay() || !foreground) {
            stopSelf();
        } else if (STOP.equals(action)) {
            stopLayers();
        } else if (STOP_FILTER.equals(action)) {
            TaskSession.filters(null, false);
        } else if (RESTORE_TONE.equals(action)) {
            ToneSession.restoreNow(this);
        } else if (PAUSE.equals(action) || RESUME.equals(action)) {
            boolean pause = PAUSE.equals(action);
            if (TaskSession.desktop) TaskSession.pause(this, pause);
            if (TaskSession.filters != null) TaskSession.filters(TaskSession.filters, pause);
        }
        return START_NOT_STICKY;
    }

    private static Entry desktopEffect() {
        return TaskSession.desktop ? TaskSession.effect : null;
    }

    private void clearTrial() {
        main.removeCallbacks(endTrial);
        trial = null;
    }

    private PendingIntent action(String action) {
        return PendingIntent.getService(this, 0, new Intent(this, OverlayService.class).setAction(action), FLAGS);
    }

    private boolean updateNotice(Entry item, FilterDesign filter, boolean effectPaused, boolean filterPaused) {
        boolean paused = (item == null || effectPaused) && (filter == null || filterPaused);
        String title = (item == null ? "" : item.title + (effectPaused ? "（暂停）" : ""))
                + (item != null && filter != null ? " + " : "")
                + (filter == null ? "" : filter.title + (filterPaused ? "（暂停）" : ""));
        if (filter != null && filter.tone != null) title += " · ADB 调色";
        if (trial != null && filter != null) title += " · 10 秒试用";
        String key = (item == null ? "" : item.id) + "/" + (filter != null) + "/" + restricted + "/" + title;
        if (foreground && key.equals(notified)) return true;
        Intent open = filter == null ? new Intent(this, TaskDetailActivity.class).putExtra("liveEffect", item.id)
                : new Intent(this, FilterCenterActivity.class);
        open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        boolean both = item != null && filter != null;
        Notification.Builder builder = new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.effect_notice).setContentTitle(restricted ? "桌面效果暂时不可用" : title)
                .setContentText(restricted ? "正在等待悬浮窗权限恢复，超时后可在伊布小屋恢复"
                        : both ? "桌面特效和滤镜，点此调整滤镜" : filter != null
                        ? "点此调整全局滤镜" : "点此调整桌面特效")
                .setContentIntent(PendingIntent.getActivity(this, 0, open, FLAGS))
                .setCategory(Notification.CATEGORY_SERVICE)
                .setOnlyAlertOnce(true).setShowWhen(false).setOngoing(true)
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .addAction(new Notification.Action.Builder(null, (paused ? "继续" : "暂停") + (both ? "全部" : ""),
                        action(paused ? RESUME : PAUSE)).build());
        if (both) builder.addAction(new Notification.Action.Builder(null, "关闭滤镜", action(STOP_FILTER)).build());
        else if (filter != null && filter.tone != null)
            builder.addAction(new Notification.Action.Builder(null, "恢复原色", action(RESTORE_TONE)).build());
        builder.addAction(new Notification.Action.Builder(null, both ? "全部关闭" : filter == null ? "关闭特效" : "关闭滤镜",
                action(STOP)).build());
        if (Build.VERSION.SDK_INT >= 31) builder.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
        try {
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(NOTICE, builder.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            } else startForeground(NOTICE, builder.build());
            foreground = true;
            notified = key;
            return true;
        } catch (IllegalStateException | SecurityException failure) {
            fail("系统未允许后台运行，请在伊布内重试");
            return false;
        }
    }

    private void checkpoint(Entry item, FilterPlan plan) {
        boolean paused = item != null && TaskSession.paused;
        boolean filterPaused = plan != null && TaskSession.filtersPaused;
        int mask = item == null ? 0 : TaskSession.sensorMask;
        if (saved != null && saved.effect == item && saved.plan == plan
                && saved.effectPaused == paused && saved.filterPaused == filterPaused && saved.mask == mask) return;
        saved = new OverlayCheckpoint(item, plan, paused, filterPaused, mask);
        saved.save(this);
    }

    private void expireRestriction() {
        if (!foreground || !restricted || destroyed) return;
        if (Settings.canDrawOverlays(this)) sync();
        else {
            // Retire without erasing the recovery record. Never draw without permission.
            finishService();
            stopLayers();
        }
    }

    private void sync() {
        if (destroyed || !foreground) return;
        Entry item = desktopEffect();
        FilterPlan plan = TaskSession.filters;
        if (item == null && plan == null) {
            if (trial == null) OverlayCheckpoint.forget(this);
            clearTrial();
            saved = null;
            finishService();
            return;
        }
        if (trial != null && trial != plan) clearTrial();
        if (trial == null) checkpoint(item, plan);
        else if (item != null) checkpoint(item, null);
        boolean blocked = !Settings.canDrawOverlays(this);
        if (blocked != restricted) {
            restricted = blocked;
            main.removeCallbacks(expireRestriction);
            if (blocked) main.postDelayed(expireRestriction, PERMISSION_GRACE_MS);
        }
        FilterDesign design = plan == null ? null : plan.now();
        if (!updateNotice(item, design, TaskSession.paused, TaskSession.filtersPaused)) return;
        if (TaskSession.paused || TaskSession.showingWallpaper()) item = null;
        if (TaskSession.filtersPaused) design = null;
        boolean suspended = blocked || !getSystemService(PowerManager.class).isInteractive()
                || getSystemService(KeyguardManager.class).isKeyguardLocked();
        ToneSession.sync(this, plan, suspended ? null : design);
        if (suspended || (item == null && design == null) || TaskSession.inApp()) {
            detach();
            return;
        }
        int radius = design == null ? 0 : plan.blur;
        if (radius == 0 && !FilterPlan.draws(design)) {
            // A clear canvas still counts as an obscuring window in InputDispatcher.
            // Do not put one over the launcher for system-only or zero-strength recipes.
            if (root != null && item == null) detach();
            watchTone(design == null ? null : design.tone);
            if (item == null) return;
            design = null;
        } else watchTone(null);
        try {
            if (root == null || displayed != item) {
                detachWindow();
                attach(item, design, radius);
            } else if (shown != design || blur != radius) {
                LayoutParams params = (LayoutParams) root.getLayoutParams();
                setDesign(params, design, radius);
                windows.updateViewLayout(root, params);
            }
            if (scene != null) scene.enableSensors(Signal.overlaySignals(item.creative, TaskSession.sensorMask));
        } catch (WindowManager.BadTokenException | WindowManager.InvalidDisplayException | SecurityException
                 | IllegalArgumentException | IllegalStateException failure) {
            fail("无法显示桌面特效或滤镜，请检查悬浮窗权限");
        }
    }

    private void watchTone(SystemTone tone) {
        if (tone != null && (tone.signal == null || tone.react == 0 || tone.signal.sensitive())) tone = null;
        if (sensorTarget == tone) return;
        if (toneSensors != null) toneSensors.stop();
        toneSensors = null;
        sensorTarget = tone;
        if (tone != null) {
            toneSensors = new SensorStream(this, null, (signal, values) -> {
                if (sensorTarget != null && sensorTarget.signal == signal) ToneSession.sample(sensorTarget, values);
            });
            toneSensors.start(java.util.EnumSet.of(tone.signal));
        }
    }

    private void attach(Entry item, FilterDesign design, int radius) {
        Context ui = this;
        if (Build.VERSION.SDK_INT >= 30) {
            Display display = getSystemService(DisplayManager.class).getDisplay(Display.DEFAULT_DISPLAY);
            if (display == null) { fail("没有可用的显示屏"); return; }
            ui = createDisplayContext(display).createWindowContext(LayoutParams.TYPE_APPLICATION_OVERLAY, null);
        }
        windows = ui.getSystemService(WindowManager.class);
        float threshold = VisualCapabilities.touchThreshold(this);
        if (threshold <= 0) { fail("此设备不支持触摸穿透，请改用应用内运行"); return; }
        boolean feedback = item != null && EffectPrefs.taps(this);
        LayoutParams params = windowParams(threshold, feedback);
        effectAlpha = item != null && item.creative != null ? Math.min(params.alpha, .56f) : params.alpha;
        filterAlpha = filterOpacity(threshold);
        params.flags |= LayoutParams.FLAG_HARDWARE_ACCELERATED;
        root = new FrameLayout(ui) {
            @Override protected void onAttachedToWindow() {
                super.onAttachedToWindow();
                if (Build.VERSION.SDK_INT >= 33 && getRootSurfaceControl() != null) {
                    try { getRootSurfaceControl().setTouchableRegion(new Region()); }
                    catch (UnsupportedOperationException unavailable) {
                        // The window remains non-touchable on builds without surface region support.
                    }
                }
            }
        };
        tint = new ScreenFilterView(ui, ToneSession::sample);
        root.addView(tint, -1, -1);
        setDesign(params, design, radius);
        if (item != null) {
            scene = new EffectStage(ui, item, true, error -> main.post(() -> {
                if (displayed == item && desktopEffect() == item) {
                    Toast.makeText(this, "特效绘制失败，已停止该特效", Toast.LENGTH_LONG).show();
                    TaskSession.closeEffect(this);
                }
            }));
            root.addView(scene.view, -1, -1);
            if (feedback) enableFeedback(root, scene);
        }
        windows.addView(root, params);
        displayed = item;
    }

    @SuppressWarnings("deprecation")
    private void setDesign(LayoutParams params, FilterDesign design, int radius) {
        shown = design;
        params.alpha = design == null ? effectAlpha : filterAlpha;
        tint.setFilter(design);
        tint.setActive(design != null);
        tint.setVisibility(design == null ? android.view.View.GONE : android.view.View.VISIBLE);
        fitFilterWindow(params, design != null);
        blur = radius;
        if (Build.VERSION.SDK_INT >= 31) {
            params.setBlurBehindRadius(radius);
            if (radius > 0) params.flags |= LayoutParams.FLAG_BLUR_BEHIND;
            else params.flags &= ~LayoutParams.FLAG_BLUR_BEHIND;
        }
    }

    // Leave room for two surfaces during a window transition. Android combines their
    // obscuring opacities as 1 - (1 - a)^2, even when the painted pixels are transparent.
    static float filterOpacity(float threshold) {
        float limit = Math.min(1f, Math.max(0f, threshold));
        return Math.min(.48f, .98f * limit / (1f + (float) Math.sqrt(1f - limit)));
    }

    // A filter can join or leave a running effect without replacing the window.
    // Draw behind transparent bars, leaving the bars and their input to System UI.
    static void fitFilterWindow(LayoutParams params, boolean enabled) {
        if (Build.VERSION.SDK_INT >= 30) {
            params.setFitInsetsTypes(enabled ? 0 : WindowInsets.Type.systemBars());
            params.layoutInDisplayCutoutMode = enabled ? LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                    : LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_DEFAULT;
        } else {
            int flags = LayoutParams.FLAG_LAYOUT_IN_SCREEN | LayoutParams.FLAG_LAYOUT_NO_LIMITS;
            if (enabled) params.flags |= flags;
            else params.flags &= ~flags;
            if (Build.VERSION.SDK_INT >= 28) {
                params.layoutInDisplayCutoutMode = enabled ? LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
                        : LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_DEFAULT;
            }
        }
    }

    // ACTION_OUTSIDE is only a non-positional cue. This window cannot own or perform clicks.
    @android.annotation.SuppressLint("ClickableViewAccessibility")
    private static void enableFeedback(FrameLayout root, EffectStage view) {
        if (view.view instanceof EffectView particles) particles.waitForPulse();
        TapPulse pulse = new TapPulse();
        root.setOnTouchListener((v, event) -> {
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
                LayoutParams.FLAG_NOT_FOCUSABLE | LayoutParams.FLAG_NOT_TOUCHABLE | LayoutParams.FLAG_NOT_TOUCH_MODAL,
                PixelFormat.TRANSLUCENT);
        if (feedback) params.flags |= LayoutParams.FLAG_WATCH_OUTSIDE_TOUCH;
        params.alpha = Math.min(.75f, threshold);
        params.setTitle("EEVEE desktop effect");
        return params;
    }

    private void detach() {
        watchTone(null);
        detachWindow();
    }

    private void detachWindow() {
        if (root == null) return;
        if (scene != null) scene.release();
        tint.release();
        try { windows.removeViewImmediate(root); }
        catch (IllegalArgumentException alreadyRemoved) { /* WindowManager revoked the window. */ }
        root = null;
        tint = null;
        shown = null;
        scene = null;
        displayed = null;
        windows = null;
    }

    private void fail(String reason) {
        Toast.makeText(this, reason, Toast.LENGTH_LONG).show();
        finishService();
        stopLayers();
    }

    private void stopLayers() {
        if (TaskSession.filters != null) TaskSession.filters(null, false);
        if (TaskSession.desktop) TaskSession.closeEffect(this);
    }

    private void finishService() {
        ToneSession.sync(this, null, null);
        main.removeCallbacks(expireRestriction);
        restricted = false;
        detach();
        foreground = false;
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
    }

    @Override public void onDestroy() {
        ToneSession.sync(this, null, null);
        destroyed = true;
        TaskSession.unwatch(refresh);
        getSystemService(AppOpsManager.class).stopWatchingMode(permissionChanged);
        unregisterReceiver(screen);
        main.removeCallbacksAndMessages(null);
        detach();
        stopLayers();
        super.onDestroy();
    }
}
