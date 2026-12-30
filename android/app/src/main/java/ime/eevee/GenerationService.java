package ime.eevee;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;

/** Only a user-confirmed generation can start this service. No prompts in system intents. */
public final class GenerationService extends Service {
    private static final int NOTICE = 8306;
    private static final String CHANNEL = "terminal_generation";
    private GenerationQueue queue;
    private int lastStart;
    private boolean foreground;
    private String summary;

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        lastStart = startId;
        queue = GenerationQueue.get(this);
        try {
            update(queue.running(), queue.waiting());
        } catch (RuntimeException denied) {
            queue.lost(null, "未能启动后台生成，请打开伊布后重试。");
            stopSelf(startId);
            return START_NOT_STICKY;
        }
        queue.attach(this);
        // A restart can never repeat a potentially billable request.
        return START_NOT_STICKY;
    }

    void update(int running, int waiting) {
        String text = (running == 0 ? "正在准备" : running + " 个生成中")
                + (waiting == 0 ? "" : " · " + waiting + " 个排队") + " · 点按管理";
        if (foreground && text.equals(summary)) return;
        NotificationManager manager = getSystemService(NotificationManager.class);
        if (!foreground) manager.createNotificationChannel(
                new NotificationChannel(CHANNEL, "终端生成进度", NotificationManager.IMPORTANCE_LOW));
        Intent open = new Intent(this, TerminalActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        PendingIntent pending = PendingIntent.getActivity(this, NOTICE, open,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        Notification.Builder note = new Notification.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.effect_notice).setContentTitle("伊布终端")
                .setContentText(text).setContentIntent(pending).setOnlyAlertOnce(true)
                .setOngoing(true).setShowWhen(false).setCategory(Notification.CATEGORY_SERVICE)
                .setVisibility(Notification.VISIBILITY_SECRET);
        if (Build.VERSION.SDK_INT >= 31) note.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
        if (foreground) {
            try { manager.notify(NOTICE, note.build()); }
            catch (SecurityException notificationsOff) { return; }
        } else if (Build.VERSION.SDK_INT >= 29) {
            startForeground(NOTICE, note.build(), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC);
        } else startForeground(NOTICE, note.build());
        summary = text;
        foreground = true;
    }

    void drained() {
        if (stopSelfResult(lastStart)) {
            stopForeground(STOP_FOREGROUND_REMOVE);
            foreground = false;
        }
    }

    @Override public void onTimeout(int startId, int type) {
        if (queue != null) queue.lost(this, "已达到系统后台运行时限，进度已保留。");
        stopSelf();
    }

    @Override public void onDestroy() {
        if (queue != null) queue.lost(this, "后台服务已结束，未自动重发。");
        super.onDestroy();
    }
}
