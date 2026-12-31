package ime.eevee;

import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.ServiceConnection;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Message;
import android.os.Messenger;
import android.os.SharedMemory;
import android.system.ErrnoException;
import android.system.OsConstants;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.Semaphore;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;

/** The only output of a disposable offline run is a local classification and bounded counters.
 * No guest logs, saved state, pixels or hardware values ever become the repair instruction. */
final class TrialReport {
    enum Mode {
        APP("应用"), DESKTOP("桌面"), DRAW("特效");
        final String label;
        Mode(String name) { label=name; }
    }
    enum Status {
        PASS(false,"启动正常"),
        SCRIPT(true,"脚本启动出错，请检查变量、函数和初始化顺序"),
        UNDEFINED(true,"脚本引用了未定义的变量或函数，请检查拼写、依赖与加载顺序"),
        TYPE(true,"脚本遇到类型错误，请检查空元素和接口参数"),
        SCENE(true,"桌面回调异常，请检查 ee.onDesktop 注册及每个图标返回的坐标和数量"),
        DRAW(true,"特效绘制出错，请检查 draw 函数和画布接口"),
        EMPTY(true,"启动后没有页面内容，请提供可见界面和加载提示"),
        NO_FRAME(false,"启动后未收到画面帧，请在预览中确认显示效果"),
        FLAT(false,"画面接近纯色，请预览确认是否需要交互或设备输入"),
        DEVICE(false,"有操作需要真实设备或授权，请在预览中验证"),
        TIMEOUT(false,"未在试运行时限内完成，请在预览中检查启动和循环"),
        UNAVAILABLE(false,"设备未能完成试运行，请手动预览");
        final boolean repairable;
        final String label;
        Status(boolean repairable,String label) { this.repairable=repairable; this.label=label; }
    }

    final Mode mode;
    final Status status;
    final int line, startup, frames, gap, memory;
    TrialReport(Mode mode,Status status,int line,int startup,int frames,int gap,int memory) {
        this.mode=mode;
        this.status=status;
        this.line=line;
        this.startup=startup;
        this.frames=frames;
        this.gap=gap;
        this.memory=memory;
    }
    String issue() {
        return mode.label+"试运行"+(line>0?" · 打包后第 "+line+" 行":"")+" · "+status.label;
    }
    String details() {
        StringBuilder out=new StringBuilder(issue());
        if (startup>0) out.append("\n启动 ").append(startup).append(" ms");
        if (frames>0) out.append(" · 收到 ").append(frames).append(" 帧");
        if (frames>1 && gap>0) out.append(" · 最长间隔 ").append(gap).append(" ms");
        if (memory>0) out.append("\n试运行进程 PSS 约 ").append(memory).append(" MiB");
        if (startup>0) out.append("\n小尺寸离线画面，含静止时间。实际帧率请在前台测量。");
        return out.toString();
    }

    private static TrialReport fallback(Mode mode,Status status) {
        return new TrialReport(mode,status,0,0,0,0,0);
    }
    // At most one extra WebView at a time. Other workers keep receiving their AI responses.
    private static final Semaphore SLOT = new Semaphore(1,true);

    // Messenger calls are one-way. A valid project can exceed Binder's available async buffer
    // space well before it reaches our source limit. Share just UTF-16 code units, never a path.
    @android.annotation.TargetApi(28)
    private static SharedMemory prepareSource(Bundle input,String code) throws ErrnoException {
        if (code.length()<=16384) {
            input.putString("source",code);
            return null;
        }
        SharedMemory region=SharedMemory.create("EEVEE-trial",code.length()*2);
        try {
            ByteBuffer bytes=region.mapReadWrite();
            try { bytes.asCharBuffer().put(code); }
            finally { SharedMemory.unmap(bytes); }
            if (!region.setProtect(OsConstants.PROT_READ)) throw new IllegalStateException("read-only map");
            input.putParcelable("text",region);
            return region;
        } catch (ErrnoException | RuntimeException e) {
            region.close();
            throw e;
        }
    }

    @SuppressWarnings("deprecation")
    static String readSource(Bundle input) {
        if (!input.containsKey("text")) return input.getString("source","");
        if (Build.VERSION.SDK_INT<28) return "";
        try (SharedMemory region=input.getParcelable("text")) {
            if (region==null || region.getSize()>CodeBook.LIMIT*2 || (region.getSize()&1)!=0) return "";
            ByteBuffer bytes=region.mapReadOnly();
            try { return bytes.asCharBuffer().toString(); }
            finally { SharedMemory.unmap(bytes); }
        } catch (ErrnoException | RuntimeException invalid) { return ""; }
    }

    static TrialReport run(Context context,Mode mode,String code) throws IOException {
        if (Build.VERSION.SDK_INT<28 || code.length()>CodeBook.LIMIT)
            return fallback(mode,Status.UNAVAILABLE);
        if (Looper.myLooper()==Looper.getMainLooper()) throw new IllegalStateException("worker only");
        Context app=context.getApplicationContext();
        AtomicReference<TrialReport> result=new AtomicReference<>(fallback(mode,Status.UNAVAILABLE));
        CountDownLatch done=new CountDownLatch(1);
        Bundle input=new Bundle();
        ServiceConnection connection=new ServiceConnection() {
            @Override public void onServiceConnected(ComponentName name,IBinder binder) {
                if (done.getCount()==0) return;
                try {
                    Message start=Message.obtain(null,1);
                    start.replyTo=new Messenger(new Handler(Looper.getMainLooper(),msg->{
                        Bundle b=msg.getData();
                        if (msg.what==2 && msg.arg1>=0 && msg.arg1<Status.values().length)
                            result.set(new TrialReport(mode,Status.values()[msg.arg1],b.getInt("line"),
                                    b.getInt("startup"),b.getInt("frames"),b.getInt("gap"),b.getInt("pss")));
                        done.countDown();
                        return true;
                    }));
                    start.arg1=mode.ordinal();
                    start.setData(input);
                    new Messenger(binder).send(start);
                } catch (android.os.RemoteException | RuntimeException unavailable) { done.countDown(); }
            }
            @Override public void onServiceDisconnected(ComponentName name) { done.countDown(); }
            @Override public void onBindingDied(ComponentName name) { done.countDown(); }
            @Override public void onNullBinding(ComponentName name) { done.countDown(); }
        };
        boolean acquired=false,bound=false;
        SharedMemory region=null;
        try {
            SLOT.acquire();
            acquired=true;
            region=prepareSource(input,code);
            bound=app.bindService(new Intent(app,TrialService.class),connection,
                    Context.BIND_AUTO_CREATE | Context.BIND_NOT_FOREGROUND);
            if (bound && !done.await(14,TimeUnit.SECONDS)) return fallback(mode,Status.TIMEOUT);
            return result.get();
        } catch (InterruptedException stop) {
            Thread.currentThread().interrupt();
            throw new IOException("已停止试运行");
        } catch (ErrnoException | RuntimeException unavailable) {
            return fallback(mode,Status.UNAVAILABLE);
        } finally {
            done.countDown();
            if (bound) try { app.unbindService(connection); } catch(RuntimeException ignored) {}
            if (region!=null) region.close();
            if (acquired) SLOT.release();
        }
    }
}
