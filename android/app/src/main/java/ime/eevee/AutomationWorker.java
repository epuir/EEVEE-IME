package ime.eevee;

import android.app.Service;
import android.content.*;
import android.os.*;
import java.util.function.BiConsumer;

/** Isolated uid, no Android interfaces into JS. One request in flight across all rules. */
public final class AutomationWorker extends Service {
    private HandlerThread thread;
    private Messenger endpoint;
    private final Handler watchdog=new Handler(Looper.getMainLooper());
    @Override public IBinder onBind(Intent intent) {
        thread=new HandlerThread("automation-js");
        thread.start();
        endpoint=new Messenger(new Handler(thread.getLooper(),msg->{
            Runnable kill=()->android.os.Process.killProcess(android.os.Process.myPid());
            watchdog.postDelayed(kill,1800);
            Message reply=Message.obtain(null,msg.what);
            try { reply.getData().putString("ok",AutomationJs.evaluate(msg.getData().getString("source",""))); }
            catch (Exception | LinkageError failure) {
                String error=failure.getMessage();
                reply.getData().putString("error",error==null?"后台代码运行失败":error.substring(0,Math.min(error.length(),180)));
            } finally { watchdog.removeCallbacks(kill); }
            try { msg.replyTo.send(reply); } catch (RemoteException ignored) { }
            return true;
        }));
        return endpoint.getBinder();
    }
    @Override public void onDestroy() {
        if (thread!=null) thread.quitSafely();
        super.onDestroy();
    }

    static final class Client implements AutoCloseable {
        private final Context context;
        private final Handler main=new Handler(Looper.getMainLooper());
        private final Messenger replies=new Messenger(new Handler(Looper.getMainLooper(),msg->{
            if (msg.what==this.token && this.callback!=null)
                finish(msg.getData().getString("ok"),msg.getData().getString("error"));
            return true;
        }));
        private ServiceConnection connection;
        private Messenger remote;
        private BiConsumer<String,String> callback;
        private String code;
        private int token;
        private final Runnable timeout=()->fail("后台执行超时");
        Client(Context context) { this.context=context; }

        void execute(String source,BiConsumer<String,String> result) {
            token++;code=source;callback=result;
            main.postDelayed(timeout,6000);
            if (remote!=null) { send();return; }
            connection=new ServiceConnection() {
                @Override public void onServiceConnected(ComponentName name,IBinder binder) {
                    if (connection!=this) return;
                    remote=new Messenger(binder);
                    send();
                }
                @Override public void onServiceDisconnected(ComponentName name) {
                    if (connection==this) fail("自动化进程中断");
                }
                @Override public void onBindingDied(ComponentName name) { onServiceDisconnected(name); }
                @Override public void onNullBinding(ComponentName name) { onServiceDisconnected(name); }
            };
            try {
                if (!context.bindService(new Intent(context,AutomationWorker.class),connection,Context.BIND_AUTO_CREATE))
                    fail("无法连接后台执行器");
            } catch (RuntimeException invalid) { fail("设备无法启动后台执行器"); }
        }
        private void send() {
            Message msg=Message.obtain(null,token);
            msg.replyTo=replies;
            msg.getData().putString("source",code);
            try { remote.send(msg); }
            catch (RemoteException | RuntimeException e) { fail("无法提交后台代码"); }
        }
        private void finish(String value,String error) {
            main.removeCallbacks(timeout);
            var current=callback;
            code=null;callback=null;
            if (current!=null) current.accept(value,error);
        }
        private void release() {
            if (connection!=null) try { context.unbindService(connection); } catch (RuntimeException ignored) {}
            connection=null;remote=null;
        }
        private void fail(String error) { release();finish(null,error); }
        @Override public void close() {
            main.removeCallbacksAndMessages(null);
            release();callback=null;code=null;
        }
    }
}
