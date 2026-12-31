package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Message;
import android.os.Messenger;
import android.os.RemoteException;

/** Main-thread coordinator. Each result belongs to a single binding. */
final class ScriptRunner implements ServiceConnection {
    static final int TIMEOUT = 30000;
    static final int LIMIT = 64_000;
    interface Result { void finish(int code, String output); }

    private final Handler main = new Handler(Looper.getMainLooper());
    private final Context context;
    private final Messenger replies = new Messenger(new Handler(Looper.getMainLooper(), this::receive));
    private final Message request;
    private Result callback;
    private Messenger worker;
    private boolean bound;

    ScriptRunner(Context context, boolean python, String script, String input, Result callback) {
        this.context = context.getApplicationContext();
        this.callback = callback;
        request = Message.obtain(null, ScriptService.RUN, python ? 1 : 0, 0);
        request.replyTo = replies;
        request.getData().putString("script", script);
        request.getData().putString("stdin", input);
    }

    void start() {
        String script = request.getData().getString("script", "");
        String input = request.getData().getString("stdin", "");
        if (script.trim().isEmpty() || script.length() > LIMIT || input.length() > LIMIT
                || script.indexOf(0) != -1) {
            end(-1, "请检查脚本和输入内容，长度上限为 " + LIMIT + " 字符");
            return;
        }
        try {
            Intent intent = new Intent(context, ScriptService.class);
            if (android.os.Build.VERSION.SDK_INT >= 29) {
                bound = context.bindIsolatedService(intent, Context.BIND_AUTO_CREATE,
                        "job" + android.os.SystemClock.elapsedRealtimeNanos(), context.getMainExecutor(), this);
            } else {
                bound = context.bindService(intent, this, Context.BIND_AUTO_CREATE);
            }
        } catch (SecurityException denied) {
            bound = false;
        }
        if (!bound) end(-1, "此设备无法启动隔离进程");
        else main.postDelayed(() -> end(-1, "运行超过 30 秒，已停止"), TIMEOUT);
    }

    @Override public void onServiceConnected(ComponentName name, IBinder binder) {
        if (callback == null) return;
        try {
            worker = new Messenger(binder);
            worker.send(request);
        } catch (RemoteException died) {
            onServiceDisconnected(name);
        }
    }

    private boolean receive(Message message) {
        if (message.what != ScriptService.RESULT || callback == null) return false;
        if (message.sendingUid != message.arg2 || message.sendingUid == android.os.Process.myUid()) {
            end(-1, "隔离进程身份不匹配");
        } else {
            end(message.arg1, message.getData().getString("output", ""));
        }
        return true;
    }

    @Override public void onServiceDisconnected(ComponentName name) { end(-1, "脚本进程已退出"); }
    @Override public void onNullBinding(ComponentName name) { end(-1, "脚本服务不可用"); }
    @Override public void onBindingDied(ComponentName name) { onServiceDisconnected(name); }

    void cancel() { end(-1, "已停止运行"); }

    private void end(int code, String text) {
        if (callback == null) return;
        main.removeCallbacksAndMessages(null);
        Result result = callback;
        callback = null;
        if (worker != null) {
            try { worker.send(Message.obtain(null, ScriptService.STOP)); }
            catch (RemoteException ignored) { /* already stopped */ }
        }
        if (bound) context.unbindService(this);
        result.finish(code, text);
    }
}
