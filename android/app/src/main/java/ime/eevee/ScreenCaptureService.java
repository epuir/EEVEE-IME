package ime.eevee;

import android.app.Activity;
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
import android.graphics.Bitmap;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.view.inputmethod.EditorInfo;
import android.widget.Toast;

import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Objects;
import java.util.Set;
import java.util.function.Consumer;

/** Routes explicit previews to a single screenshot, the picker or a projection. Main thread only. */
public final class ScreenCaptureService extends Service {
    private static final String CHANNEL = "keyboard_capture";
    private static final String STOP = "ime.eevee.capture.STOP";
    private static final String UNTIL_LOCK = "captureUntilLock";
    private static final String DIRECT = "captureSystemShot";
    private static final String FAILED = "无法截取当前画面，请重试或关闭截图";
    private static Request pending;
    private static ScreenCaptureService live;
    private static final Set<Runnable> observers = new HashSet<>();
    static void watch(Runnable observer) { observers.add(observer); }
    static void unwatch(Runnable observer) { observers.remove(observer); }
    static void changed() {
        new Handler(Looper.getMainLooper()).post(() -> {
            for (Runnable observer : new HashSet<>(observers)) observer.run();
        });
    }

    static boolean untilLock(Context context) {
        return context.getSharedPreferences("keyboard", MODE_PRIVATE).getBoolean(UNTIL_LOCK, false);
    }

    static boolean direct(Context context) {
        return Build.VERSION.SDK_INT >= 30
                && context.getSharedPreferences("keyboard", MODE_PRIVATE).getBoolean(DIRECT, false);
    }

    static void chooseDirect(Context context) {
        if (Build.VERSION.SDK_INT < 30) return;
        stopSharing();
        context.getSharedPreferences("keyboard", MODE_PRIVATE).edit()
                .putBoolean(UNTIL_LOCK, false).putBoolean(DIRECT, true).apply();
        changed();
    }

    static void untilLock(Context context, boolean enabled) {
        boolean wasDirect = direct(context);
        context.getSharedPreferences("keyboard", MODE_PRIVATE).edit()
                .putBoolean(UNTIL_LOCK, enabled).remove(DIRECT).apply();
        if (wasDirect && Build.VERSION.SDK_INT >= 30) {
            cancelDirect("截图模式已更改");
            SystemShotService.disable();
        }
        if (!enabled) stopSharing();
        changed();
    }

    static boolean sharing() { return live != null && live.keep; }

    static void stopSharing() {
        if (live != null) live.end("已停止屏幕共享");
    }

    private static final class Request {
        final long id = SystemClock.elapsedRealtimeNanos();
        final KeyboardService owner;
        final String app;
        final int field, type;
        final boolean direct;
        final Handler timer = new Handler(Looper.getMainLooper());
        ScreenCaptureService service;
        EditorReturn result;

        Request(KeyboardService ime, EditorInfo target, boolean direct) {
            owner = ime;
            this.direct = direct;
            app = target.packageName;
            field = target.fieldId;
            type = target.inputType;
        }

        void timeout(long ms, String message) {
            timer.removeCallbacksAndMessages(null);
            timer.postDelayed(() -> finish(null, message), ms);
        }

        // Only accept the compact keyboard bounds. Give the host a chance to resize and finish
        // scrolling its messages, then compare again before asking either backend for pixels.
        void awaitLayout(ScreenFrame previous, Consumer<ScreenFrame> capture) {
            if (this != pending) return;
            try {
                ScreenFrame current = owner.captureArea();
                if (current != null && current.matches(previous)) {
                    capture.accept(current);
                } else {
                    timer.postDelayed(() -> awaitLayout(current, capture), current == null ? 50 : 280);
                }
            } catch (RuntimeException | OutOfMemoryError failure) {
                finish(null, FAILED);
            }
        }

        void finish(Bitmap image, String error) {
            finishBatch(image == null ? null : Collections.singletonList(image), error);
        }

        void finishBatch(List<Bitmap> images, String error) {
            if (this != pending) return;
            pending = null;
            timer.removeCallbacksAndMessages(null);
            if (result != null) {
                if (result.images != images) KeyboardImages.discardUnpublished(result.images);
                result = null;
            }
            if (service != null) service.finishFrame(images != null);
            if (images != null || error != null) owner.captureFinished(images, error);
        }
    }

    static boolean capturing(KeyboardService owner) {
        return pending != null && pending.owner == owner;
    }

    static boolean keepsDraftAcrossFocus(KeyboardService owner) {
        return capturing(owner) && !pending.direct;
    }

    static void cancelDirect(String reason) {
        if (pending != null && pending.direct) pending.finish(null, reason);
    }

    static boolean acceptsDirect(long id, ScreenFrame frame) {
        return pending != null && pending.id == id && pending.direct && direct(pending.owner)
                && frame.matches(pending.owner.captureArea());
    }

    static void directResult(long id, Bitmap image, String error) {
        if (pending != null && pending.id == id && pending.direct) pending.finish(image, error);
        else if (image != null) image.recycle();
    }

    static boolean matches(KeyboardService owner, EditorInfo target) {
        return capturing(owner) && target != null && Objects.equals(target.packageName, pending.app)
                && target.fieldId == pending.field && target.inputType == pending.type;
    }

    static void request(KeyboardService owner, EditorInfo target, boolean pick, int existing, int usedPixels) {
        if (pending != null) pending.finish(null, null);
        if (pick || !untilLock(owner)) stopSharing();
        Request request = new Request(owner, target, !pick && direct(owner));
        pending = request;
        if (request.direct && Build.VERSION.SDK_INT >= 30) {
            request.timeout(4500, "系统截图超时，请重新预览或点「选图」");
            request.awaitLayout(null, frame -> {
                if (!direct(owner)) request.finish(null, "截图模式已更改，请重新预览");
                else SystemShotService.capture(request.id, frame);
            });
            return;
        }
        if (!pick && sharing()) {
            if (live.display == null || !live.unlocked()) {
                stopSharing();
                request.finish(null, "共享已结束，请解锁后再预览");
            } else {
                live.prepare(request, false);
            }
            return;
        }
        request.timeout(6000, "未能打开系统窗口，请检查伊布的后台弹窗权限");
        try {
            owner.startActivity(new Intent(owner, ScreenConsentActivity.class)
                    .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS)
                    .putExtra("id", request.id).putExtra("pick", pick)
                    .putExtra("existing", existing).putExtra("usedPixels", usedPixels)
                    .putExtra("remaining", KeyboardImages.MAX - existing));
        } catch (RuntimeException e) {
            request.finish(null, "无法打开系统窗口，请检查弹窗权限");
        }
    }

    static void cancel(KeyboardService owner) {
        if (capturing(owner)) pending.finish(null, null);
    }

    static boolean expects(long id) {
        return pending != null && !pending.direct && pending.id == id && pending.service == null && pending.result == null;
    }

    static void awaitingConsent(long id, boolean pick) {
        if (expects(id)) pending.timeout(pick ? 120000 : 60000, pick ? "选图超时，请重试" : "截屏授权超时，请重试");
    }

    static void reject(long id, String message) {
        returnToEditor(id, null, message);
    }

    static void returnToEditor(long id, List<Bitmap> picked, String message) {
        if (!expects(id)) {
            KeyboardImages.discardUnpublished(picked);
            return;
        }
        Request request = pending;
        request.timeout(EditorReturn.LIFETIME, "等待原输入框超时，请重新操作");
        // The broker finishes after handing us the batch. Never publish into its input client.
        request.result = new EditorReturn(picked, request.timer, request.owner::editorReady, request.owner::restoreAfterConsent,
                () -> request.finishBatch(picked, message),
                () -> Toast.makeText(request.owner, picked != null
                        ? "图片已选好，请在 30 秒内点回原输入框预览" : "请点回原输入框继续编辑", Toast.LENGTH_LONG).show());
    }

    static void editorChanged(KeyboardService owner) {
        if (capturing(owner) && pending.result != null) pending.result.editorChanged();
    }

    private final Handler main = new Handler(Looper.getMainLooper());
    private Request request;
    private MediaProjection projection;
    private VirtualDisplay display;
    private ImageReader reader;
    private ScreenFrame frame;
    private boolean keep, watchingScreen;
    private long sessionId;
    private final BroadcastReceiver screenOff = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (Intent.ACTION_SCREEN_OFF.equals(intent.getAction())) end("屏幕已关闭，共享已停止");
        }
    };
    private final MediaProjection.Callback callback = new MediaProjection.Callback() {
        @Override public void onStop() {
            end("系统已停止屏幕共享");
        }
    };

    private boolean unlocked() {
        return getSystemService(PowerManager.class).isInteractive()
                && !getSystemService(KeyguardManager.class).isKeyguardLocked();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent != null && STOP.equals(intent.getAction())) {
            if (sessionId == intent.getLongExtra("session", 0)) end("已停止屏幕共享");
            else if (live != this) stopSelf(startId);
            return START_NOT_STICKY;
        }
        if (live == this) return START_NOT_STICKY;
        if (intent == null || !expects(intent.getLongExtra("id", 0))) {
            stopSelf(startId);
            return START_NOT_STICKY;
        }
        live = this;
        sessionId = pending.id;
        keep = untilLock(this);
        try {
            NotificationManager notifications = getSystemService(NotificationManager.class);
            notifications.createNotificationChannel(new NotificationChannel(CHANNEL, "AI 指令截图",
                    NotificationManager.IMPORTANCE_LOW));
            Notification.Builder builder = new Notification.Builder(this, CHANNEL).setSmallIcon(R.drawable.effect_notice)
                    .setContentTitle(keep ? "伊布 · 屏幕共享中" : "正在截取一张画面")
                    .setContentText(keep ? "仅预览截图或追加截图时取图。息屏即结束，点此停止共享" : "在伊布键盘确认后才会发送")
                    .setOngoing(true);
            if (keep) {
                PendingIntent stop = PendingIntent.getService(this, startId,
                        new Intent(this, ScreenCaptureService.class).setAction(STOP).putExtra("session", sessionId),
                        PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
                builder.setContentIntent(stop).addAction(new Notification.Action.Builder(
                        android.graphics.drawable.Icon.createWithResource(this, R.drawable.effect_notice),
                        "停止共享", stop).build());
            }
            Notification notice = builder.build();
            if (Build.VERSION.SDK_INT >= 29) {
                startForeground(136, notice, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            } else {
                startForeground(136, notice);
            }
            IntentFilter off = new IntentFilter(Intent.ACTION_SCREEN_OFF);
            if (Build.VERSION.SDK_INT >= 33) registerReceiver(screenOff, off, RECEIVER_NOT_EXPORTED);
            else registerReceiver(screenOff, off);
            watchingScreen = true;
            if (!unlocked()) throw new IllegalStateException("Screen is locked");
            Intent grant = Build.VERSION.SDK_INT >= 33 ? intent.getParcelableExtra("consent", Intent.class)
                    : intent.getParcelableExtra("consent");
            projection = getSystemService(MediaProjectionManager.class)
                    .getMediaProjection(Activity.RESULT_OK, grant);
            // Separate handler so cancelling frame retries never drops the system stop event.
            projection.registerCallback(callback, new Handler(Looper.getMainLooper()));
            prepare(pending, true);
            if (keep) changed();
        } catch (RuntimeException e) {
            release();
            if (expects(sessionId)) pending.finish(null, FAILED);
        }
        return START_NOT_STICKY;
    }

    private void prepare(Request next, boolean afterDialog) {
        request = next;
        request.service = this;
        request.timeout(5500, "截图超时，请回到原输入框重试");
        // Only the first preview needs to wait out Android's sharing dialog.
        main.postDelayed(() -> {
            if (request != next) return;
            if (afterDialog) next.owner.restoreAfterConsent();
            next.awaitLayout(null, this::captureFrame);
        }, afterDialog ? 700 : 0);
    }

    private void captureFrame(ScreenFrame ready) {
        if (request == null) return;
        frame = ready;
        reader = ImageReader.newInstance(frame.width, frame.height, PixelFormat.RGBA_8888, 2);
        reader.setOnImageAvailableListener(this::readFrame, main);
        if (display == null) {
            display = projection.createVirtualDisplay("EEVEE keyboard preview", frame.width, frame.height,
                    frame.density, DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR, reader.getSurface(), null, main);
            if (display == null) request.finish(null, FAILED);
        } else {
            display.resize(frame.width, frame.height, frame.density);
            display.setSurface(reader.getSurface());
        }
    }

    private void readFrame(ImageReader source) {
        if (request == null || reader != source) return;
        Bitmap result;
        try (Image image = source.acquireLatestImage()) {
            if (image == null) return;
            if (frame.matches(request.owner.captureArea())) {
                Image.Plane plane = image.getPlanes()[0];
                result = frame.crop(plane.getBuffer(), plane.getRowStride(), plane.getPixelStride());
            } else result = null;
        } catch (RuntimeException | OutOfMemoryError e) {
            request.finish(null, FAILED);
            return;
        }
        if (result == null) {
            request.finish(null, "输入框或屏幕已变化，请重新截图");
        } else if (ScreenFrame.isBlank(result)) {
            request.finish(null, "共享画面为空，已停止共享。若能手动截图，请截好后点「选图」。");
        } else {
            request.finish(result, null);
        }
    }

    private void finishFrame(boolean success) {
        request = null;
        frame = null;
        main.removeCallbacksAndMessages(null);
        if (success && keep && display != null && untilLock(this) && unlocked()) {
            try {
                // No attached surface, frame buffers, editor reference or timer between requests.
                display.setSurface(null);
                reader.close();
                reader = null;
                return;
            } catch (RuntimeException invalid) {
                // The system may already have revoked the display. Fail closed.
            }
        }
        release();
    }

    private void end(String reason) {
        if (live != this) return;
        keep = false;
        if (request != null) request.finish(null, reason);
        else release();
    }

    private void release() {
        if (live == this) live = null;
        keep = false;
        if (watchingScreen) {
            unregisterReceiver(screenOff);
            watchingScreen = false;
        }
        if (display != null) display.release();
        if (reader != null) reader.close();
        if (projection != null) {
            projection.unregisterCallback(callback);
            projection.stop();
        }
        display = null;
        reader = null;
        projection = null;
        stopForeground(STOP_FOREGROUND_REMOVE);
        stopSelf();
        changed();
    }

    @Override public void onTaskRemoved(Intent rootIntent) {
        end("已停止屏幕共享");
        super.onTaskRemoved(rootIntent);
    }

    @Override public void onDestroy() {
        end(FAILED);
        super.onDestroy();
    }
}
