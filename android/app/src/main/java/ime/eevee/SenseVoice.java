package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Build;
import android.os.IBinder;
import android.os.RemoteException;
import android.os.SystemClock;

import java.io.IOException;
import java.util.Arrays;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/** The main thread binds and cancels. Only the recognition worker waits for or calls the decoder. */
final class SenseVoice implements ServiceConnection {
    private final Context app;
    private final CountDownLatch connected = new CountDownLatch(1);
    private volatile ISenseVoice decoder;
    private volatile boolean bound;

    SenseVoice(Context context) { app = context.getApplicationContext(); }

    boolean start() {
        Intent intent = new Intent(app, SenseVoiceService.class);
        try {
            if (Build.VERSION.SDK_INT >= 29) {
                bound = app.bindIsolatedService(intent, Context.BIND_AUTO_CREATE,
                        "speech" + SystemClock.elapsedRealtimeNanos(), app.getMainExecutor(), this);
            } else bound = app.bindService(intent, this, Context.BIND_AUTO_CREATE);
        } catch (RuntimeException denied) { bound = false; }
        return bound;
    }

    @Override public void onServiceConnected(ComponentName name, IBinder service) {
        if (bound) decoder = ISenseVoice.Stub.asInterface(service);
        connected.countDown();
    }

    @Override public void onServiceDisconnected(ComponentName name) { close(); }
    @Override public void onBindingDied(ComponentName name) { close(); }
    @Override public void onNullBinding(ComponentName name) { close(); }

    void close() {
        if (bound) {
            bound = false;
            try { app.unbindService(this); } catch (IllegalArgumentException ignored) { }
        }
        decoder = null;
        connected.countDown();
    }

    String preview(float[] pcm) throws IOException { return recognize(pcm, false); }

    String decode(float[] pcm) throws IOException { return recognize(pcm, true); }

    private void checkActive() throws IOException {
        if (!bound || Thread.currentThread().isInterrupted()) throw new IOException("已取消听写");
    }

    // Keep snapshots serialized even when the microphone stops during a preview.
    // close() deliberately does not acquire this lock, so cancellation can kill a busy decoder.
    private synchronized String recognize(float[] pcm, boolean isFinal) throws IOException {
        if (pcm == null || pcm.length == 0 || pcm.length > DictationMic.RATE * 30) {
            throw new IOException("听写录音为空或超过 30 秒");
        }
        try {
            ISenseVoice service = connected.await(10, TimeUnit.SECONDS) ? decoder : null;
            if (service == null) {
                throw new IOException("离线引擎启动失败，请检查可用内存后再试");
            }
            for (int i = 0; i < pcm.length; i += ISenseVoice.CHUNK_SAMPLES) {
                checkActive();
                int end = Math.min(pcm.length, i + ISenseVoice.CHUNK_SAMPLES);
                float[] chunk = Arrays.copyOfRange(pcm, i, end);
                try { service.accept(chunk, i, pcm.length); }
                finally { Arrays.fill(chunk, 0f); }
            }
            checkActive();
            String result = service.decode(isFinal);
            checkActive();
            if (result == null) throw new IOException("离线模型加载或识别失败，请重试");
            return clean(result);
        } catch (InterruptedException interrupted) {
            Thread.currentThread().interrupt();
            throw new IOException("听写已停止", interrupted);
        } catch (RemoteException | RuntimeException lost) {
            throw new IOException("离线识别进程已退出，请释放内存后重试", lost);
        }
    }

    static String clean(String text) {
        // SenseVoice can prefix the transcript with language, emotion and event tags.
        return text.replaceAll("<\\|[^|<>]{1,64}\\|>", "").trim();
    }
}
