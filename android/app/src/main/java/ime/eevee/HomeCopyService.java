package ime.eevee;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.ComponentName;
import android.content.ContentProviderClient;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.ImageDecoder;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.RemoteException;
import android.os.SharedMemory;
import android.os.SystemClock;
import java.io.IOException;
import java.io.InterruptedIOException;
import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/** One user-initiated import. Only the visible editor may bring a launcher forward.
 * A notification returns the user to the draft; never change HOME or relaunch from background. */
public final class HomeCopyService extends Service {
    private static final String CHANNEL="home_import";
    private static final int NOTICE=4837, RESULT=4838;
    private static final String STOP="ime.eevee.STOP_HOME_COPY";
    private static final Handler UI=new Handler(Looper.getMainLooper());
    private static Job current;
    private Job running;

    static final class Job {
        final String id=UUID.randomUUID().toString();
        final ComponentName choice;
        final List<LocalOpen.App> apps;
        final HomeLayout template, direct;
        final boolean includeTheme;
        boolean mergeSync, partial;
        final CountDownLatch opened=new CountDownLatch(1);
        final long start=SystemClock.elapsedRealtime();
        volatile String progress="正在连接本机 ADB…";
        volatile boolean ready,cancelled,done;
        boolean launched;
        HomeLayout result;
        String detail;
        Job(ComponentName choice,List<LocalOpen.App> apps,HomeLayout template,HomeLayout direct,boolean includeTheme) {
            this.choice=choice;
            this.apps=new ArrayList<>(apps);
            this.template=template;
            this.direct=direct;
            this.includeTheme=includeTheme;
        }
        void check() throws IOException {
            if (cancelled || Thread.currentThread().isInterrupted()) throw new InterruptedIOException("已取消扫描。");
            if (SystemClock.elapsedRealtime()-start>HomeSource.LIFE) throw new IOException("扫描超时，已停止。");
        }
        void cancel() { cancelled=true; opened.countDown(); }
    }

    static Job current() { return current; }

    static boolean canNotify(Context context) {
        NotificationManager manager=context.getSystemService(NotificationManager.class);
        manager.createNotificationChannel(new NotificationChannel(CHANNEL,"桌面导入进度",NotificationManager.IMPORTANCE_LOW));
        return manager.areNotificationsEnabled() &&
                manager.getNotificationChannel(CHANNEL).getImportance()!=NotificationManager.IMPORTANCE_NONE;
    }

    static void begin(Context context,Job job) {
        if (current!=null) throw new IllegalStateException();
        current=job;
        try {
            context.startForegroundService(new Intent(context,HomeCopyService.class).putExtra("id",job.id));
        } catch (RuntimeException failed) { current=null; throw failed; }
    }

    static void take(Context context,Job job) {
        if (job!=current || !job.done) return;
        current=null;
        context.getSystemService(NotificationManager.class).cancel(RESULT);
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    @Override public int onStartCommand(Intent intent,int flags,int startId) {
        Job job=current;
        if (job==null || job.done || intent==null || !job.id.equals(intent.getStringExtra("id"))) {
            if (running==null) stopSelf();
            return START_NOT_STICKY;
        }
        if (STOP.equals(intent.getAction())) {
            job.cancel();
        } else if (running==null) {
            running=job;
            try {
                startForeground(NOTICE,note(job,false));
                new Thread(() -> run(job),"home-import").start();
            } catch (RuntimeException denied) {
                finish(job,null,"无法启动扫描，请允许伊布在前台显示导入进度。");
            }
        }
        return START_NOT_STICKY;
    }

    private Notification note(Job job,boolean complete) {
        Intent review=new Intent(this,HomeImportActivity.class).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK |
                Intent.FLAG_ACTIVITY_REORDER_TO_FRONT | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        int flags=PendingIntent.FLAG_IMMUTABLE|PendingIntent.FLAG_UPDATE_CURRENT;
        Notification.Builder b=new Notification.Builder(this,CHANNEL).setSmallIcon(R.drawable.effect_notice)
                .setVisibility(Notification.VISIBILITY_SECRET).setOnlyAlertOnce(true).setShowWhen(false)
                .setContentTitle(!complete?"伊布 · 正在继承原桌面":job.result!=null?"伊布 · 桌面草稿已就绪":"伊布 · 已停止桌面导入")
                .setContentText(!complete ? job.progress : job.result!=null ? "点此检查布局，确认后应用" : "点此返回继承原桌面")
                .setOngoing(!complete).setAutoCancel(complete)
                .setContentIntent(PendingIntent.getActivity(this,NOTICE,review,flags));
        if (!complete) {
            if (Build.VERSION.SDK_INT>=31) b.setForegroundServiceBehavior(Notification.FOREGROUND_SERVICE_IMMEDIATE);
            Intent stop=new Intent(this,HomeCopyService.class).setAction(STOP).putExtra("id",job.id);
            b.addAction(new Notification.Action.Builder(null,"停止扫描",PendingIntent.getService(this,NOTICE,stop,flags)).build());
        } else b.setTimeoutAfter(15*60_000);
        return b.build();
    }

    @android.annotation.SuppressLint("MissingPermission")
    private void progress(Job job,String message) throws IOException {
        job.check();
        job.progress=message;
        UI.post(() -> {
            if (job==running && !job.done && !job.cancelled) {
                try { getSystemService(NotificationManager.class).notify(NOTICE,note(job,false)); }
                catch (RuntimeException refused) { job.cancel(); }
            }
        });
    }

    @android.annotation.SuppressLint("MissingPermission")
    private void finish(Job job,HomeLayout layout,String text) {
        if (job!=running) return;
        running=null;
        job.result=job.cancelled ? null : layout;
        job.detail=job.cancelled ? "已取消扫描，原布局未变。" : text;
        job.done=true;
        stopForeground(STOP_FOREGROUND_REMOVE);
        if (job.launched) try {
            getSystemService(NotificationManager.class).notify(RESULT,note(job,true));
        } catch (RuntimeException ignored) { /* The editor also checks for a pending result on resume. */ }
        Context app=getApplicationContext();
        String id=job.id;
        UI.postDelayed(() -> { if (current!=null && id.equals(current.id)) take(app,current); },15*60_000);
        stopSelf();
    }

    @Override public void onDestroy() {
        if (running!=null) {
            running.cancel();
            running.detail="扫描中断，原布局未变。";
            running.done=true;
            running=null;
        }
        super.onDestroy();
    }

    private void run(Job job) {
        HomeLayout direct=job.direct;
        HomeLayout out=null;
        String summary;
        try (Connection remote=new Connection(this,job)) {
            Bundle args=new Bundle();
            args.putString("home",job.choice.flattenToString());
            args.putBoolean("needLayout",direct==null);
            Bundle response=remote.call(HomeSource.OPEN,args);
            if (direct==null) direct=HomeExport.parse(response.getString("xml"),job.apps,job.template);
            job.partial=direct==null;
            job.check();
            if (direct!=null && !job.includeTheme) {
                out=direct;
                summary="通过本机 ADB 读取了桌面布局，使用系统提供的图标。";
            } else {
                progress(job,"正在打开原桌面…");
                job.ready=true;
                if (!job.opened.await(8,TimeUnit.SECONDS)) throw new IOException("请在继承页面开始扫描。");
                job.check();
                HomeLayout visual=remote.scan(response.getBoolean("reconnected"));
                out=merge(direct,visual);
                summary=direct==null ? "自动扫描了 "+visual.pages.size()+" 页。请检查图标和空位，必要时调整网格后重试。" :
                        "保留直接导入的布局，已尝试从画面补充主题图标。";
                if (visual.pages.size()==12) summary+=" 已达到 12 页上限。";
                else if (direct==null && visual.pages.size()==1) summary+=" 如果还有其他页，请检查起始页和系统的模拟滑动限制。";
            }
        } catch (Exception | OutOfMemoryError error) {
            out=direct;
            summary=(out==null?"":"已保留直接读取的布局。")+
                    (error instanceof IOException && error.getMessage()!=null ? error.getMessage() :
                            "自动扫描未完成。请确认原桌面可用，或改用选择截图。");
        }
        HomeLayout result=out;
        String detail=summary;
        UI.post(() -> finish(job,result,detail));
    }

    static HomeLayout merge(HomeLayout direct,HomeLayout visual) {
        if (direct==null) return visual;
        if (visual.themed && HomeIconTheme.valid(visual.themeId)) {
            direct.themeId=visual.themeId;
            direct.themed=true;
        }
        if (visual.searchBar && !direct.searchBar) {
            direct.searchBar=true;
            direct.searchTop=visual.searchTop;
        }
        return direct;
    }

    private final class Connection implements AutoCloseable {
        final Job job;
        final ContentProviderClient client;
        Connection(Context c,Job job) throws IOException {
            this.job=job;
            client=c.getContentResolver().acquireContentProviderClient(Uri.parse("content://"+c.getPackageName()+".homecopy"));
            if (client==null) throw new IOException("无法连接本机 ADB 服务。");
        }
        Bundle call(String op,Bundle input) throws IOException {
            job.check();
            try {
                Bundle reply=client.call(op,job.id,input);
                if (reply==null) throw new IOException("本机 ADB 无响应。");
                if (reply.containsKey("error")) throw new IOException(reply.getString("error"));
                job.check();
                return reply;
            } catch (RemoteException e) { throw new IOException("本机 ADB 服务中断。"); }
        }
        @Override public void close() {
            try { client.call(HomeSource.CLOSE,job.id,new Bundle()); }
            catch (RemoteException | RuntimeException ignored) { /* Session also expires on the remote side. */ }
            client.close();
        }
        private Bitmap frame(SharedMemory buffer) throws Exception {
            if (Build.VERSION.SDK_INT<30) throw new IOException("自动扫描需要 Android 11。");
            Bundle input=new Bundle();
            input.putParcelable("buffer",buffer);
            int size=call(HomeSource.FRAME,input).getInt("size");
            ByteBuffer data=buffer.mapReadOnly();
            try {
                data.limit(size);
                return ImageDecoder.decodeBitmap(ImageDecoder.createSource(data),(decoder,info,source) -> {
                    decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
                    int w=info.getSize().getWidth(),h=info.getSize().getHeight();
                    float scale=Math.min(1,Math.min(1440f/w,3200f/h));
                    if (scale<1) decoder.setTargetSize(Math.round(w*scale),Math.round(h*scale));
                });
            } finally { SharedMemory.unmap(data); }
        }
        HomeLayout scan(boolean reconnected) throws Exception {
            if (Build.VERSION.SDK_INT<30) throw new IOException("自动扫描需要 Android 11。");
            boolean ready=false;
            for (int i=0;i<12 && !ready;i++) {
                Thread.sleep(250);
                ready=call(HomeSource.FOCUS,new Bundle()).getBoolean("ok");
            }
            if (!ready) throw new IOException("无法确认原桌面在前台。请先将它设为默认主屏，再重试。");
            Thread.sleep(400);
            call(HomeSource.FIRST,new Bundle());
            // A temporary wireless debugging banner may cover the native search field.
            if (reconnected) {
                progress(job,"正在等待连接横幅消失…");
                for (int i=0;i<8;i++) {
                    Thread.sleep(500);
                    if (!call(HomeSource.FOCUS,new Bundle()).getBoolean("ok")) throw new IOException(HomeSource.LEFT);
                }
            }
            HomeScan.Session session=new HomeScan.Session(getApplicationContext(),job.apps,job.template);
            try (SharedMemory memory=SharedMemory.create("EEVEE-home",HomeSource.CAPACITY)) {
                List<HomeScan.Fingerprint> seen=new ArrayList<>();
                for (int i=0;i<12;i++) {
                    progress(job,"正在检查第 "+(i+1)+" 页 · 请勿触摸屏幕");
                    if (i>0) call(HomeSource.NEXT,new Bundle());
                    Thread.sleep(i==0?800:680);
                    Bitmap page=frame(memory);
                    try {
                        HomeScan.Fingerprint mark=HomeScan.fingerprint(page);
                        if (seen.stream().anyMatch(mark::same)) break;
                        seen.add(mark);
                        session.add(page);
                    } finally { page.recycle(); }
                }
                progress(job,"正在整理图标和布局…");
                return session.finish();
            }
        }
    }
}
