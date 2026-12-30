package ime.eevee;

import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.net.Uri;
import android.os.Binder;
import android.os.Build;
import android.os.Bundle;
import android.os.Process;
import android.os.SystemClock;

import java.io.IOException;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

/** App-private RPC into the same process that owns the paired key and local ADB client. */
public final class ToneProvider extends ContentProvider {
    static final String APPLY = "apply", RESTORE = "restore", PROBE = "probe", CHECK = "check";
    static final String RUNTIME_QUERY = "runtimeQuery";

    @Override public boolean onCreate() { return true; }

    @Override public Bundle call(String method, String arg, Bundle args) {
        if (Binder.getCallingUid() != Process.myUid()) throw new SecurityException();
        if (RUNTIME_QUERY.equals(method)) return queryDevice(getContext().getApplicationContext(), arg);
        if (!CHECK.equals(method) && !PROBE.equals(method) && !RESTORE.equals(method) && !APPLY.equals(method))
            throw new IllegalArgumentException();
        int sat = -1, warm = 0;
        boolean gray = false, warmth = false;
        if (APPLY.equals(method)) {
            if (args == null) throw new IllegalArgumentException();
            sat = args.getInt("saturation", -1);
            warm = args.getInt("warmth");
            gray = args.getBoolean("grayLink");
            warmth = args.getBoolean("warmthLink");
            // A new, bounded value object validates both channels at the IPC boundary.
            new SystemTone(sat, warm, null, 0);
        }
        final int s = sat, w = warm;
        final boolean g = gray, h = warmth;
        Context app = getContext().getApplicationContext();
        Bundle result = new Bundle();
        try {
            return DeviceBridge.OPERATIONS.submit(() -> DeviceBridge.color(app, method, s, w, g, h)).get();
        } catch (ExecutionException failure) {
            Throwable why = failure.getCause();
            result.putString("text", why instanceof IOException && why.getMessage() != null
                    ? why.getMessage() : "系统调色不可用，请检查无线调试。");
        } catch (InterruptedException interrupted) {
            Thread.currentThread().interrupt();
            result.putString("text", "调色已中断，请检查是否需要恢复原色。");
        }
        return result;
    }

    // Recheck the exact action at the IPC boundary. Future additions to DeviceAction are opt-in.
    static DeviceAction readAction(String name) {
        return switch (name == null ? "" : name) {
            case "battery" -> DeviceAction.BATTERY;
            case "memory" -> DeviceAction.MEMORY;
            case "storage" -> DeviceAction.STORAGE;
            case "display" -> DeviceAction.DISPLAY;
            default -> throw new IllegalArgumentException("仅支持电池、内存、存储和屏幕查询");
        };
    }

    private static Bundle queryDevice(Context app, String name) {
        DeviceAction action = readAction(name);
        if (action.writes) throw new IllegalArgumentException();
        long requested = SystemClock.elapsedRealtime();
        Future<String> task = DeviceBridge.OPERATIONS.submit(() -> {
            if (SystemClock.elapsedRealtime() - requested > 5000) throw new IOException("本机 ADB 正忙，请稍后重试");
            if (Build.VERSION.SDK_INT < 30) throw new IOException("本机 ADB 需要 Android 11 或更高版本");
            boolean temporary = !DeviceBridge.connected();
            try {
                if (temporary) {
                    int port = DeviceBridge.lastPort(app);
                    if (!DeviceBridge.validPort(port) || !DeviceBridge.paired(app))
                        throw new IOException("请先在「本机 ADB」配对并连接一次");
                    DeviceBridge.connect(app, port);
                }
                return DeviceBridge.execute(app, action);
            } finally {
                if (temporary) DeviceBridge.disconnect();
            }
        });
        Bundle result = new Bundle();
        try {
            // Connect, two display reads and disconnect each have their own 12 s bridge timeout.
            result.putString("text", task.get(60, TimeUnit.SECONDS));
            result.putBoolean("ok", true);
        } catch (ExecutionException failure) {
            Throwable why = failure.getCause();
            result.putString("text", why instanceof IOException && why.getMessage() != null
                    ? why.getMessage() : "读取失败，请在「本机 ADB」检查连接");
        } catch (InterruptedException | TimeoutException stopped) {
            task.cancel(false); // Never interrupt an active operation on the shared connection.
            if (stopped instanceof InterruptedException) Thread.currentThread().interrupt();
            result.putString("text", "查询中断，请在「本机 ADB」检查连接");
        }
        return result;
    }

    @Override public String getType(Uri uri) { return null; }
    @Override public Cursor query(Uri uri, String[] columns, String where, String[] values, String order) {
        throw new UnsupportedOperationException();
    }
    @Override public Uri insert(Uri uri, ContentValues values) { throw new UnsupportedOperationException(); }
    @Override public int delete(Uri uri, String where, String[] values) { throw new UnsupportedOperationException(); }
    @Override public int update(Uri uri, ContentValues values, String where, String[] args) {
        throw new UnsupportedOperationException();
    }
}
