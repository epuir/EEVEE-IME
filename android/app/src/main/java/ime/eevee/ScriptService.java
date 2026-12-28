package ime.eevee;

import android.app.Service;
import android.content.Intent;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Message;
import android.os.Messenger;
import android.os.Process;
import android.os.RemoteException;

import java.io.IOException;
import static java.nio.charset.StandardCharsets.UTF_8;

/**
 * One job per isolated UID. No credentials, content resolver, path or file
 * descriptor from the IME crosses the boundary. The caller supplies plain text.
 */
public final class ScriptService extends Service {
    static final int RUN = 1, STOP = 2, RESULT = 3;
    private final Handler main = new Handler(Looper.getMainLooper(), this::receive);
    private final Messenger requests = new Messenger(main);
    private boolean started;

    @Override public IBinder onBind(Intent intent) {
        return requests.getBinder();
    }

    private boolean receive(Message request) {
        if (request.what == STOP) {
            exit();
        } else if (request.what == RUN && request.replyTo != null && !started) {
            started = true;
            Messenger callback = request.replyTo;
            String script = request.getData().getString("script", "");
            String stdin = request.getData().getString("stdin", "");
            boolean usePython = request.arg1 == 1;
            main.postDelayed(this::exit, ScriptRunner.TIMEOUT + 2000);
            new Thread(() -> run(callback, usePython, script, stdin), "isolated-script").start();
        }
        return true;
    }

    private void run(Messenger callback, boolean usePython, String script, String stdin) {
        int status = -1;
        String text;
        try {
            if (Process.myUid() == getApplicationInfo().uid) {
                throw new IOException("没有独立的系统身份，已取消运行");
            }
            byte[] bytes;
            if (usePython) {
                System.loadLibrary("eeveepython");
                bytes = python(getApplicationInfo().sourceDir + "/assets/python",
                        getApplicationInfo().nativeLibraryDir, script.getBytes(UTF_8), stdin.getBytes(UTF_8));
            } else {
                System.loadLibrary("eeveeshell");
                bytes = shell(script.getBytes(UTF_8), stdin.getBytes(UTF_8));
            }
            if (bytes == null) throw new IOException("没有返回结果");
            String result = new String(bytes, UTF_8);
            int split = result.indexOf('\n');
            status = Integer.parseInt(result.substring(0, split));
            text = result.substring(split + 1);
        } catch (Exception | LinkageError error) {
            text = "执行失败 · " + error.getMessage();
        }
        Message done = Message.obtain(null, RESULT, status, Process.myUid());
        done.getData().putString("output", text);
        try {
            callback.send(done);
        } catch (RemoteException ignored) {
            exit();
        }
    }

    private static native byte[] python(String modules, String libdir, byte[] script, byte[] input);

    private static native byte[] shell(byte[] script, byte[] input);

    private void exit() {
        Process.killProcess(Process.myPid());
    }

    @Override public void onDestroy() {
        super.onDestroy();
        exit();
    }
}
