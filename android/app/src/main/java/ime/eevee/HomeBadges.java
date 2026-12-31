package ime.eevee;

import android.app.Activity;
import android.app.NotificationManager;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.Toast;
import java.lang.ref.WeakReference;
import java.util.Collections;
import java.util.HashSet;
import java.util.Set;
import java.util.WeakHashMap;

/** Dots and opt-in package events only. No titles, notification payloads or history. */
public final class HomeBadges extends NotificationListenerService {
    private static final WeakHashMap<Icon,Boolean> visible = new WeakHashMap<>();
    private static WeakReference<HomeBadges> listener = new WeakReference<>(null);
    private static Set<String> active = Collections.emptySet();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable refresh = this::read;

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("home_workspace",MODE_PRIVATE);
    }
    static boolean connected() { return listener.get()!=null; }
    private static boolean enabled(Context c) { return prefs(c).getBoolean("dots",false); }

    static void settings(Activity ui) {
        boolean granted = false;
        try {
            if (Build.VERSION.SDK_INT>=27) granted = ui.getSystemService(NotificationManager.class)
                    .isNotificationListenerAccessGranted(new ComponentName(ui,HomeBadges.class));
            else granted = listener.get()!=null;
        } catch (RuntimeException unavailable) { granted = listener.get()!=null; }
        boolean on = enabled(ui);
        boolean open = !granted;
        Prompt.Builder dialog = new Prompt.Builder(ui).setTitle("通知圆点")
                .setMessage((on ? granted ? "已开启" : "等待系统授权" : "未开启")
                        + "。有新通知时在图标右上角显示圆点。\n\n系统的通知使用权可以读取通知内容。圆点只在本机判断应用是否有可显示的通知。另行授权的联动作品能收到所选应用的通知变化或播放器信息。伊布不读取通知正文。关闭圆点后可在系统设置里撤销授权。")
                .setNegativeButton("取消",null)
                .setPositiveButton(on ? "关闭圆点" : granted ? "开启圆点" : "开启并去授权",(d,v) -> {
                    prefs(ui).edit().putBoolean("dots",!on).apply();
                    HomeBadges service = listener.get();
                    if (on) publish(Collections.emptySet());
                    else if (open) access(ui);
                    else if (service!=null) service.schedule();
                    else try { requestRebind(new ComponentName(ui,HomeBadges.class)); }
                        catch (RuntimeException denied) { access(ui); }
                });
        if (on || granted) dialog.setNeutralButton("系统设置",(d,v) -> access(ui));
        dialog.show().getButton(Prompt.BUTTON_POSITIVE).setFilterTouchesWhenObscured(true);
    }

    private static void access(Activity ui) {
        try { ui.startActivity(new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)); }
        catch (RuntimeException unavailable) {
            Toast.makeText(ui,"请在系统设置中搜索「通知使用权」", Toast.LENGTH_LONG).show();
        }
    }

    @Override public void onListenerConnected() {
        listener = new WeakReference<>(this);
        schedule();
    }
    @Override public void onListenerDisconnected() { clear(); }
    @Override public void onDestroy() { clear(); super.onDestroy(); }
    private void clear() {
        handler.removeCallbacks(refresh);
        if (listener.get()==this) {
            listener.clear();
            publish(Collections.emptySet());
        }
    }
    private void onChange(StatusBarNotification n,boolean posted) {
        schedule();
        if (listener.get()==this && n!=null && !n.isOngoing()
                && android.os.Process.myUserHandle().equals(n.getUser()))
            ScenePorts.notice(n.getPackageName(),posted);
    }
    @Override public void onNotificationPosted(StatusBarNotification n, RankingMap ranks) { onChange(n,true); }
    @Override public void onNotificationRemoved(StatusBarNotification n, RankingMap ranks) { onChange(n,false); }
    @Override public void onNotificationRankingUpdate(RankingMap ranks) { schedule(); }

    private void schedule() {
        if (listener.get()!=this || !enabled(this)) return;
        handler.removeCallbacks(refresh);
        handler.postDelayed(refresh,180);
    }
    private void read() {
        if (!enabled(this) || listener.get()!=this) return;
        HashSet<String> present = new HashSet<>();
        try {
            StatusBarNotification[] list = getActiveNotifications();
            RankingMap ranks = getCurrentRanking();
            Ranking rank = new Ranking();
            if (list!=null && ranks!=null) for (StatusBarNotification n : list) {
                if (n!=null && android.os.Process.myUserHandle().equals(n.getUser()) && !n.isOngoing()
                        && ranks.getRanking(n.getKey(),rank) && rank.canShowBadge()) present.add(n.getPackageName());
            }
        } catch (RuntimeException revoked) { present.clear(); }
        publish(present);
    }
    private static void publish(Set<String> next) {
        if (active.equals(next)) return;
        active = next;
        for (Icon icon : visible.keySet()) icon.invalidate();
    }

    @android.annotation.SuppressLint("ViewConstructor")
    static final class Icon extends FrameLayout {
        private final HomeWorkspace.Slot slot;
        private final Paint dot = new Paint(Paint.ANTI_ALIAS_FLAG);

        Icon(Context c, View image, HomeWorkspace.Slot slot) {
            super(c);
            this.slot = slot;
            addView(image,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
            setClipChildren(false);
            setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
        }
        @Override protected void onAttachedToWindow() {
            super.onAttachedToWindow();
            visible.put(this,true);
        }
        @Override protected void onDetachedFromWindow() {
            visible.remove(this);
            super.onDetachedFromWindow();
        }
        @Override protected void dispatchDraw(Canvas canvas) {
            super.dispatchDraw(canvas);
            if (active.isEmpty()) return;
            for (LocalOpen.App app : slot.apps) if (active.contains(app.component.getPackageName())) {
                float r = getWidth()*.103f, x = getWidth() - r, y = r;
                dot.setColor(0xfffafafa);
                canvas.drawCircle(x,y,r*1.22f,dot);
                dot.setColor(0xfff13d51);
                canvas.drawCircle(x,y,r,dot);
                break;
            }
        }
    }
}
