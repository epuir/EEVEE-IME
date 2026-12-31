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
import android.content.res.Configuration;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.provider.Settings;
import android.widget.Toast;

import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.function.Consumer;

/** One foreground notification for the panel, window programs and independently managed rules. */
public final class MiniService extends Service {
    private static final String RUNNING = "mini_running", ALERTS = "mini_reminders";
    private static final String START = "ime.eevee.MINI_START", STOP = "ime.eevee.MINI_STOP";
    private static final String PROGRAM = "ime.eevee.WINDOW_START", END = "ime.eevee.WINDOW_STOP";
    private static final int NOTICE = 171, REMINDER = 172;
    private static final int FLAGS = PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT;
    private static final Set<Runnable> listeners = new LinkedHashSet<>();
    private static WeakReference<MiniService> current = new WeakReference<>(null);

    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable refresh = this::storeChanged;
    private final AppOpsManager.OnOpChangedListener permission = (op, pkg) -> main.post(this::screenChanged);
    private String floatId = "";
    private MiniSpec floatDesign;
    private String floatCode;
    private MiniFloat window;
    private final LinkedHashMap<String,RuleJob> rules = new LinkedHashMap<>();
    private final ProgramTasks programs = new ProgramTasks(this, this::publish);
    private boolean floatPaused;
    private boolean foreground, destroyed, watching;
    private int lastStart;

    // A program must never cover its own stop controls, even during a restart.
    private static int terminalCount;

    static boolean managing() { return terminalCount > 0; }

    // Hide program panels for the entire lifetime of a native review, including nested dialogs.
    static void protect(android.app.Dialog dialog) {
        android.view.View decor = dialog.getWindow().getDecorView();
        decor.addOnAttachStateChangeListener(new android.view.View.OnAttachStateChangeListener() {
            @Override public void onViewAttachedToWindow(android.view.View view) { terminalVisible(true); }
            @Override public void onViewDetachedFromWindow(android.view.View view) {
                terminalVisible(false);
                view.removeOnAttachStateChangeListener(this);
            }
        });
        if (decor.isAttachedToWindow()) terminalVisible(true);
    }

    static void terminalVisible(boolean visible) {
        boolean before = managing();
        terminalCount = Math.max(0, terminalCount + (visible ? 1 : -1));
        if (before != managing()) {
            for (ProgramWindows job : programs()) job.conceal(managing());
        }
    }

    static List<ProgramWindows> programs() {
        MiniService service = current.get();
        return service == null ? java.util.Collections.emptyList() : service.programs.all();
    }

    static ProgramWindows program(String id) {
        MiniService service = current.get();
        return service == null ? null : service.programs.find(id);
    }

    static boolean startProgram(Page ui, String id, int sensors, boolean music) {
        if (!allowed(ui, null, false, CodeBook.load(ui, id))) return false;
        try {
            ui.startForegroundService(new Intent(ui, MiniService.class).setAction(PROGRAM)
                    .putExtra("id", id).putExtra("sensors", sensors).putExtra("music", music));
            return true;
        } catch (RuntimeException denied) {
            notice(ui, "无法启动程序，请在伊布内重试");
            return false;
        }
    }

    static void stopProgram(String id) {
        MiniService service = current.get();
        if (service == null || service.programs.find(id) == null) return;
        service.programs.remove(id);
        service.publish();
    }

    static void control(ProgramWindows job, boolean pause, boolean restart) {
        MiniService service = current.get();
        if (service == null || service.programs.find(job.id) != job) return;
        if (restart) job.hide();
        job.pause(pause);
        service.screenChanged();
    }

    /** Only main-thread callbacks touch the jobs. Stale events cannot target a replacement job. */
    private final class RuleJob {
        final String id;
        final MiniSpec spec;
        MiniAutomation engine;

        RuleJob(String id, MiniSpec spec) {
            this.id = id;
            this.spec = spec;
            engine = new MiniAutomation(MiniService.this, spec.rule, this::trigger);
        }

        void trigger() {
            if (engine == null || rules.get(id) != this || !foreground || destroyed) return;
            try { fire(this); }
            catch (RuntimeException unavailable) { failedRule(this); }
        }

        void pause() {
            MiniAutomation old = engine;
            engine = null;
            if (old != null) old.stop();
        }

        void resume() {
            engine = new MiniAutomation(MiniService.this, spec.rule, this::trigger);
            engine.start(unlocked());
        }
    }

    static List<String> ruleIds() {
        MiniService service = current.get();
        return service == null ? java.util.Collections.emptyList() : new ArrayList<>(service.rules.keySet());
    }

    static boolean runningRule(String id) {
        MiniService service = current.get();
        return service != null && service.rules.containsKey(id);
    }

    static boolean rulePaused(String id) {
        MiniService service = current.get();
        RuleJob job = service == null ? null : service.rules.get(id);
        return job != null && job.engine == null;
    }

    static void pauseRule(String id, boolean paused) {
        MiniService service = current.get();
        RuleJob job = service == null ? null : service.rules.get(id);
        if (job == null || paused == (job.engine == null)) return;
        try {
            if (paused) job.pause();
            else if (service.valid(id, job.spec) && allowed(service, job.spec, true, null)) job.resume();
            else { service.closeRule(id); return; }
            service.publish();
        } catch (RuntimeException unavailable) { service.failedRule(job); }
    }

    static void stopRule(Context context, String id) {
        MiniService service = current.get();
        if (service != null && service.rules.containsKey(id)) service.closeRule(id);
        else if (id != null && !id.isEmpty()) context.getSystemService(NotificationManager.class).cancel(id, REMINDER);
    }

    static boolean paused(boolean rule) {
        MiniService service = current.get();
        return rule ? rulePaused(active(true)) : service != null && service.floatPaused;
    }

    static void pause(boolean rule, boolean value) {
        if (rule) { pauseRule(active(true), value); return; }
        MiniService service = current.get();
        if (service == null || service.window == null || service.floatPaused == value) return;
        service.floatPaused = value;
        service.screenChanged();
    }

    static String active(boolean rule) {
        MiniService service = current.get();
        if (service == null) return "";
        if (!rule) return service.floatId;
        return service.rules.isEmpty() ? "" : service.rules.keySet().iterator().next();
    }

    static void watch(Runnable listener) { listeners.add(listener); }
    static void unwatch(Runnable listener) { listeners.remove(listener); }
    private static void changed() {
        for (Runnable listener : new ArrayList<>(listeners)) listener.run();
    }

    static void start(Page ui, String id, boolean rule) {
        start(ui, id, rule, 0);
    }

    static void start(Page ui, String id, boolean rule, int sensors) {
        MiniSpec spec = MiniStore.load(ui, id);
        if (!allowed(ui, spec, rule, CodeBook.floatingSource(ui, id))) return;
        try {
            ui.startForegroundService(new Intent(ui, MiniService.class).setAction(START)
                    .putExtra("id", id).putExtra("rule", rule).putExtra("sensors", sensors));
        } catch (RuntimeException denied) {
            notice(ui, "系统未允许后台运行，请在伊布内重试");
        }
    }

    static void stop(Context context, boolean rule) {
        MiniService service = current.get();
        if (rule) stopRule(context, active(true));
        else if (service != null) service.closeFloat();
    }

    private static boolean notifications(Context app, String channel) {
        NotificationManager manager = app.getSystemService(NotificationManager.class);
        NotificationChannel existing = manager.getNotificationChannel(channel);
        return manager.areNotificationsEnabled()
                && (existing == null || existing.getImportance() != NotificationManager.IMPORTANCE_NONE);
    }

    private static boolean allowed(Context app, MiniSpec spec, boolean rule, String code) {
        if (rule ? spec == null || spec.rule == null : spec == null && code == null) notice(app, "请先保存有效的小应用设计");
        else if (!rule && !Settings.canDrawOverlays(app)) notice(app, "请先允许伊布显示在其他应用上层");
        else if (!notifications(app, RUNNING)) notice(app, "请先允许伊布的「小应用运行状态」通知，方便随时停止");
        else if (rule && !spec.rule.message.isEmpty() && !notifications(app, ALERTS))
            notice(app, "请在伊布的通知设置里允许「自动化提醒」");
        else if (rule && "shake".equals(spec.rule.trigger) && !Signal.ACCEL.supported(app))
            notice(app, "本机没有可用的加速度传感器");
        else return true;
        return false;
    }

    private static void notice(Context app, String text) {
        Toast.makeText(app, text, Toast.LENGTH_LONG).show();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public void onCreate() {
        super.onCreate();
        current = new WeakReference<>(this);
        NotificationManager manager = getSystemService(NotificationManager.class);
        NotificationChannel channel = new NotificationChannel(RUNNING, "小应用运行状态", NotificationManager.IMPORTANCE_LOW);
        channel.setShowBadge(false);
        manager.createNotificationChannel(channel);
        manager.createNotificationChannel(new NotificationChannel(ALERTS, "自动化提醒", NotificationManager.IMPORTANCE_DEFAULT));
        IntentFilter filter = new IntentFilter(Intent.ACTION_SCREEN_OFF);
        filter.addAction(Intent.ACTION_SCREEN_ON);
        filter.addAction(Intent.ACTION_USER_PRESENT);
        filter.addAction(Intent.ACTION_TIME_CHANGED);
        filter.addAction(Intent.ACTION_TIMEZONE_CHANGED);
        if (Build.VERSION.SDK_INT >= 33) registerReceiver(screen, filter, RECEIVER_NOT_EXPORTED);
        else registerReceiver(screen, filter);
        try {
            getSystemService(AppOpsManager.class).startWatchingMode(AppOpsManager.OPSTR_SYSTEM_ALERT_WINDOW,
                    getPackageName(), permission);
            watching = true;
        } catch (RuntimeException ignored) { /* Recheck on screen transitions. */ }
        MiniStore.watch(refresh);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        lastStart = startId;
        boolean rule = intent != null && intent.getBooleanExtra("rule", false);
        String id = intent == null ? null : intent.getStringExtra("id");
        if (id != null && PROGRAM.equals(intent.getAction())) {
            String code = CodeBook.load(this, id);
            if (allowed(this, null, false, code)) {
                programs.add(id, code, intent.getIntExtra("sensors",0), intent.getBooleanExtra("music",false));
                updateNotice();
                if (foreground) screenChanged();
            }
        } else if (intent != null && END.equals(intent.getAction())) {
            programs.clear();
            publish();
        } else if (id != null && START.equals(intent.getAction())) {
            MiniSpec spec = MiniStore.load(this, id);
            String code = CodeBook.floatingSource(this, id);
            if (allowed(this, spec, rule, code)) {
                if (rule) {
                    if (!rules.containsKey(id)) {
                        RuleJob job = new RuleJob(id, spec);
                        rules.put(id, job);
                        updateNotice();
                        if (foreground) {
                            try { job.engine.start(unlocked()); }
                            catch (RuntimeException unavailable) { failedRule(job); }
                        }
                    }
                } else {
                    clearFloat();
                    floatId = id;
                    floatDesign = spec;
                    floatCode = code;
                    window = new MiniFloat(this, id, spec, code, intent.getIntExtra("sensors",0), this::closeFloat);
                    updateNotice();
                    if (foreground) {
                        try { if (unlocked()) window.show(); }
                        catch (RuntimeException unavailable) { failedFloat(); }
                    }
                }
                changed();
            }
        } else if (id != null && STOP.equals(intent.getAction())) {
            if (rule) closeRule(id);
            else if (id.equals(floatId)) closeFloat();
        }
        if (!foreground) stopSelfResult(startId);
        return START_NOT_STICKY;
    }

    private void clearFloat() {
        if (window != null) window.hide();
        window = null;
        floatPaused = false;
        floatDesign = null;
        floatCode = null;
        floatId = "";
    }

    private void closeFloat() {
        if (destroyed || window == null) return;
        clearFloat();
        publish();
    }

    private void failedFloat() {
        notice(this, "无法显示悬浮组件，请检查悬浮窗权限");
        closeFloat();
    }

    private void clearRules() {
        for (RuleJob job : rules.values()) job.pause();
        rules.clear();
    }

    private void closeRule(String id) {
        RuleJob job = rules.remove(id);
        if (job == null) return;
        job.pause();
        getSystemService(NotificationManager.class).cancel(id, REMINDER);
        publish();
    }

    private void failedRule(RuleJob job) {
        if (rules.get(job.id) != job) return;
        notice(this, "无法运行「" + job.spec.title + "」，请检查传感器或通知权限");
        closeRule(job.id);
    }

    // A callback may stop a rule, including while waking from sleep or validating a saved work.
    private void eachRule(Consumer<RuleJob> action) {
        for (RuleJob job : new ArrayList<>(rules.values())) {
            if (rules.get(job.id) != job) continue;
            try { action.accept(job); }
            catch (RuntimeException unavailable) { failedRule(job); }
        }
    }

    private boolean unlocked() {
        return getSystemService(PowerManager.class).isInteractive()
                && !getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    private final BroadcastReceiver screen = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            String action = intent.getAction();
            if (Intent.ACTION_TIME_CHANGED.equals(action) || Intent.ACTION_TIMEZONE_CHANGED.equals(action)) {
                eachRule(job -> { if (job.engine != null) job.engine.resetClock(); });
            } else if (Intent.ACTION_SCREEN_OFF.equals(action)) {
                if (window != null) window.hide();
                eachRule(job -> { if (job.engine != null) job.engine.screen(false); });
                programs.show(false);
                publish();
            } else screenChanged();
        }
    };

    private void screenChanged() {
        if (!foreground || destroyed) return;
        boolean visible = unlocked();
        if (!programs.empty()) {
            if (!Settings.canDrawOverlays(this) || !notifications(this, RUNNING)) programs.clear();
            else programs.show(visible);
        }
        if (window != null) {
            try {
                if (!allowed(this, floatDesign, false, floatCode)) closeFloat();
                else if (visible && !floatPaused) window.show();
                else window.hide();
            } catch (RuntimeException unavailable) { failedFloat(); }
        }
        eachRule(job -> {
            if (!allowed(this, job.spec, true, null)) closeRule(job.id);
            else if (job.engine != null) job.engine.screen(visible);
        });
        publish();
    }

    @Override public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config);
        if (window != null || !programs.empty()) {
            if (window != null) window.hide();
            programs.show(false);
            screenChanged();
        }
    }

    private boolean valid(String id, MiniSpec design) {
        MiniSpec saved = MiniStore.load(this, id);
        return saved != null && saved.source.equals(design.source);
    }

    private void storeChanged() {
        if (destroyed) return;
        eachRule(job -> { if (!valid(job.id, job.spec)) closeRule(job.id); });
        if (window != null) {
            if (floatCode != null ? floatCode.equals(CodeBook.floatingSource(this, floatId)) : valid(floatId, floatDesign)) window.refresh();
            else closeFloat();
        }
    }

    private void fire(RuleJob job) {
        String ruleId = job.id;
        MiniSpec ruleDesign = job.spec;
        if (!valid(ruleId, ruleDesign) || !allowed(this, ruleDesign, true, null)) {
            closeRule(ruleId);
            return;
        }
        MiniSpec.Rule rule = ruleDesign.rule;
        MiniState state = MiniStore.state(this, ruleId);
        if (rule.action != null) {
            state.act(rule.action);
            MiniStore.saveState(this, ruleId, state);
        }
        if (rules.get(ruleId) != job || job.engine == null || rule.message.isEmpty()) return;
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)
                != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            failedRule(job);
            return;
        }
        String message = state.format(rule.message);
        Notification note = new Notification.Builder(this, ALERTS)
                .setSmallIcon(R.drawable.effect_notice).setContentTitle(ruleDesign.title)
                .setCategory(Notification.CATEGORY_REMINDER).setAutoCancel(true)
                .setContentText(message).setStyle(new Notification.BigTextStyle().bigText(message))
                .setVisibility(Notification.VISIBILITY_SECRET)
                .setContentIntent(open(ruleId, REMINDER)).build();
        getSystemService(NotificationManager.class).notify(ruleId, REMINDER, note);
    }

    private PendingIntent open(String id, int request) {
        Intent open = id.startsWith("code:") ? CodeRunActivity.intent(this,id.substring(5)) : MiniRunActivity.intent(this,id);
        return PendingIntent.getActivity(this, request,
                open.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), FLAGS);
    }

    private Notification.Action stopAction(String id, boolean rule) {
        Intent intent = new Intent(this, MiniService.class).setAction(STOP)
                .setData(android.net.Uri.parse("eevee://mini/stop/" + id))
                .putExtra("id", id).putExtra("rule", rule);
        return new Notification.Action.Builder(null, rule ? "停止自动化" : "关闭悬浮",
                PendingIntent.getService(this, rule ? 1 : 0, intent, FLAGS)).build();
    }

    private void publish() {
        if (destroyed) return;
        updateNotice();
        changed();
    }

    private void updateNotice() {
        if (window == null && rules.isEmpty() && programs.empty()) {
            shutdown();
            return;
        }
        RuleJob single = rules.size() == 1 ? rules.values().iterator().next() : null;
        boolean manageAll = rules.size() > 1 || !programs.empty();
        String primary = !programs.empty() ? "伊布终端 · " + programs.all().get(0).title
                : window != null ? (floatPaused ? "已暂停 · " : "悬浮 · ") + (floatCode == null ? floatDesign.title : CodeBook.title(floatCode))
                : single != null ? (single.engine == null ? "已暂停 · " : "自动化 · ") + single.spec.title
                : "伊布终端 · 小应用自动化";
        List<String> items = new ArrayList<>();
        if (!programs.empty()) {
            items.add(programs.all().size() + " 个窗口程序");
            if (programs.listening()) items.add("音乐频谱");
        }
        if (!rules.isEmpty() && manageAll) {
            int paused = 0;
            for (RuleJob job : rules.values()) if (job.engine == null) paused++;
            items.add(rules.size() + " 条自动化" + (paused == 0 ? "" : "（已暂停 " + paused + "）"));
        } else if (single != null && window != null) {
            items.add((single.engine == null ? "已暂停 · " : "自动化 · ") + single.spec.title);
        }
        items.add(manageAll ? "点按管理" : "点按查看小应用");
        String detail = String.join(" · ", items);
        PendingIntent manage = !manageAll ? open(window != null ? floatId : single.id, NOTICE)
                : PendingIntent.getActivity(this, NOTICE, new Intent(this, TerminalActivity.class)
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP), FLAGS);
        Notification.Builder builder = new Notification.Builder(this, RUNNING)
                .setSmallIcon(R.drawable.effect_notice).setContentTitle(primary).setContentText(detail)
                .setContentIntent(manage)
                .setShowWhen(false).setOnlyAlertOnce(true).setOngoing(true)
                .setVisibility(Notification.VISIBILITY_SECRET).setCategory(Notification.CATEGORY_SERVICE);
        if (window != null) builder.addAction(stopAction(floatId, false));
        if (single != null) builder.addAction(stopAction(single.id, true));
        else if (!rules.isEmpty()) builder.addAction(new Notification.Action.Builder(null, "管理自动化", manage).build());
        if (!programs.empty()) builder.addAction(new Notification.Action.Builder(null, "停止窗口程序",
                PendingIntent.getService(this, 3, new Intent(this, MiniService.class).setAction(END), FLAGS)).build());
        if (Build.VERSION.SDK_INT >= 31) builder.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
        try {
            if (foreground) getSystemService(NotificationManager.class).notify(NOTICE, builder.build());
            else if (Build.VERSION.SDK_INT >= 34)
                startForeground(NOTICE, builder.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            else startForeground(NOTICE, builder.build());
            foreground = true;
        } catch (RuntimeException failure) {
            notice(this, "系统未允许后台运行，请在伊布内重试");
            programs.clear();
            clearRules();
            clearFloat();
            shutdown();
        }
    }

    private void shutdown() {
        if (foreground) stopForeground(STOP_FOREGROUND_REMOVE);
        foreground = false;
        stopSelfResult(lastStart);
    }

    @Override public void onDestroy() {
        destroyed = true;
        if (current.get() == this) current.clear();
        MiniStore.unwatch(refresh);
        if (watching) getSystemService(AppOpsManager.class).stopWatchingMode(permission);
        unregisterReceiver(screen);
        main.removeCallbacksAndMessages(null);
        programs.clear();
        clearFloat();
        clearRules();
        if (foreground) stopForeground(STOP_FOREGROUND_REMOVE);
        changed();
        super.onDestroy();
    }
}
