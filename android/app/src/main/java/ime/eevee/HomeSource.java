package ime.eevee;

import android.app.KeyguardManager;
import android.content.ComponentName;
import android.content.ContentProvider;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ActivityInfo;
import android.content.pm.ResolveInfo;
import android.database.Cursor;
import android.net.Uri;
import android.os.Binder;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.os.Process;
import android.os.SharedMemory;
import android.os.SystemClock;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Same UID only. One bounded, non-renewable session for a user-selected HOME activity. */
public final class HomeSource extends ContentProvider {
    static final String OPEN="open", FRAME="frame", FIRST="first", NEXT="next", CLOSE="close", FOCUS="focus";
    static final String READ_LAYOUT="read_layout";
    static final int CAPACITY=16*1024*1024;
    static final long LIFE=115000;
    static final String LEFT="已离开原桌面或屏幕已锁定，扫描已停止。";
    private static final Pattern WINDOW=Pattern.compile("\\bu(\\d+)\\s+([^\\s}]+/[^\\s}]+)");
    private final Handler handler=new Handler(Looper.getMainLooper());
    private volatile String cancelled;
    // The following fields belong to DeviceBridge.OPERATIONS.
    private String ticket;
    private boolean temporary,rtl,started;
    private long end;
    private ComponentName home;
    private int frames,swipes,width,height;

    @Override public boolean onCreate() { return true; }

    static Intent intent() { return new Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME); }

    static ComponentName target(Context app, ComponentName choice) {
        if (choice==null || choice.getPackageName().equals(app.getPackageName())) return null;
        for (ResolveInfo r : app.getPackageManager().queryIntentActivities(intent(),0)) {
            ActivityInfo a=r.activityInfo;
            if (a!=null && a.exported && a.enabled && choice.equals(new ComponentName(a.packageName,a.name)))
                return a.targetActivity==null ? choice : new ComponentName(a.packageName,a.targetActivity);
        }
        return null;
    }

    static boolean focused(String status,ComponentName expected,int user) {
        if (status==null || expected==null) return false;
        boolean window=false,app=false;
        for (String row : status.split("\n")) {
            String line=row.trim();
            boolean w=line.startsWith("mCurrentFocus=");
            if (!w && !line.startsWith("mFocusedApp=")) continue;
            Matcher match=WINDOW.matcher(line);
            if (!match.find() || !Integer.toString(user).equals(match.group(1)) ||
                    !expected.equals(ComponentName.unflattenFromString(match.group(2)))) return false;
            if (w) window=true; else app=true;
        }
        return window && app;
    }

    static String exportXml(String text) {
        if (text==null || text.contains("KEY_RESULT=failure") || text.contains("KEY_RESULT=false")) return null;
        int key=text.indexOf("KEY_LAYOUT=");
        if (key<0) return null;
        int from=text.indexOf("<workspace",key+11), to=text.lastIndexOf("</workspace>");
        if (from<0 || to<=from || to-from>240000) return null;
        return text.substring(from,to+12);
    }

    static String gesture(int width,int height,boolean rtl) throws IOException {
        if (width<240 || height<=width || width>4096 || height>8192) throw new IOException("请保持手机竖屏。");
        int from=width*(rtl?19:81)/100, to=width-from, y=height*54/100;
        return "input touchscreen swipe "+from+" "+y+" "+to+" "+y+" 295";
    }

    static boolean completePng(ByteBuffer bytes) {
        int n=bytes.position();
        return n>=45 && bytes.getLong(0)==0x89504e470d0a1a0aL &&
                bytes.getInt(n-12)==0 && bytes.getLong(n-8)==0x49454e44ae426082L;
    }

    private void release(String id) {
        if (!id.equals(ticket)) return;
        ticket=null;
        home=null;
        if (temporary) DeviceBridge.disconnect();
        temporary=false;
    }

    private void active(Context app,String id) throws IOException {
        if (!id.equals(ticket) || id.equals(cancelled) || SystemClock.elapsedRealtime()>=end ||
                !app.getSystemService(PowerManager.class).isInteractive() ||
                app.getSystemService(KeyguardManager.class).isKeyguardLocked()) throw new IOException(LEFT);
    }

    private boolean check(Context app,String id) throws IOException {
        active(app,id);
        boolean ok=DeviceBridge.homeFocused(home);
        active(app,id);
        return ok;
    }

    @SuppressWarnings("deprecation")
    private Bundle perform(Context app,String id,String op,Bundle input) throws Exception {
        if (Build.VERSION.SDK_INT<30) throw new IOException("自动扫描需要 Android 11。");
        Bundle result=new Bundle();
        if (CLOSE.equals(op)) { release(id); return result; }
        if (READ_LAYOUT.equals(op)) {
            // Opted-in XML read only. No scan ticket, frame, gesture or change of focus.
            ComponentName choice=ComponentName.unflattenFromString(input.getString("home",""));
            KeyguardManager lock=app.getSystemService(KeyguardManager.class);
            if (ticket!=null || target(app,choice)==null || lock.isKeyguardLocked() ||
                    HomeExport.authority(app,choice.getPackageName())==null) return result;
            boolean reconnect=!DeviceBridge.connected();
            if (reconnect) {
                int port=DeviceBridge.lastPort(app);
                if (!DeviceBridge.paired(app) || !DeviceBridge.validPort(port))
                    throw new IOException("请先在「本机 ADB」配对并连接一次。");
                DeviceBridge.connect(app,port);
            }
            try {
                if (!lock.isKeyguardLocked())
                    result.putString("xml",DeviceBridge.homeExport(app,choice.getPackageName()));
            } finally {
                if (reconnect) DeviceBridge.disconnect();
            }
            return result;
        }
        if (OPEN.equals(op)) {
            ComponentName choice=ComponentName.unflattenFromString(input.getString("home",""));
            ComponentName activity=target(app,choice);
            if (activity==null) throw new IOException("当前无法打开所选桌面。");
            if (ticket!=null) release(ticket);
            home=activity;
            started=false;
            ticket=id;
            frames=swipes=width=height=0;
            end=SystemClock.elapsedRealtime()+LIFE;
            rtl=app.getResources().getConfiguration().getLayoutDirection()==android.view.View.LAYOUT_DIRECTION_RTL;
            handler.postDelayed(() -> DeviceBridge.OPERATIONS.execute(() -> release(id)),LIFE);
            try {
                active(app,id);
                temporary=!DeviceBridge.connected();
                result.putBoolean("reconnected",temporary);
                if (temporary) {
                    int port=DeviceBridge.lastPort(app);
                    if (!DeviceBridge.paired(app) || !DeviceBridge.validPort(port))
                        throw new IOException("原桌面未直接提供布局。请先在「本机 ADB」配对并连接，再开始扫描。");
                    DeviceBridge.connect(app,port);
                }
                active(app,id);
                if (input.getBoolean("needLayout"))
                    result.putString("xml",DeviceBridge.homeExport(app,home.getPackageName()));
                return result;
            } catch (Exception e) { release(id); throw e; }
        }
        boolean focused=check(app,id);
        if (FOCUS.equals(op)) { result.putBoolean("ok",focused); return result; }
        if (!focused) throw new IOException(LEFT);
        if (FIRST.equals(op)) {
            if (started || frames>0) throw new IOException("已经开始扫描。");
            started=true;
            // A HOME key goes to the default launcher, never use it with an alternate source.
            ResolveInfo selected=app.getPackageManager().resolveActivity(intent(),android.content.pm.PackageManager.MATCH_DEFAULT_ONLY);
            if (selected!=null && selected.activityInfo!=null) {
                ActivityInfo a=selected.activityInfo;
                if (home.equals(new ComponentName(a.packageName,a.targetActivity==null?a.name:a.targetActivity))
                        && check(app,id)) DeviceBridge.homeMove(0,0,false,true);
            }
        } else if (NEXT.equals(op)) {
            if (swipes>=11 || frames<=swipes) throw new IOException("已达到翻页上限。");
            DeviceBridge.homeMove(width,height,rtl,false);
            swipes++;
        } else if (FRAME.equals(op)) {
            if (++frames>24) throw new IOException("已达到采集上限。");
            try (SharedMemory memory=input.getParcelable("buffer")) {
                if (memory==null || memory.getSize()!=CAPACITY) throw new IOException("无法分配桌面画面缓存。");
                ByteBuffer data=memory.mapReadWrite();
                try {
                    int size=DeviceBridge.homeFrame(data);
                    if (!check(app,id)) throw new IOException(LEFT);
                    int w=data.getInt(16),h=data.getInt(20);
                    gesture(w,h,rtl);
                    if (width>0 && (w!=width || h!=height)) throw new IOException("屏幕尺寸发生变化，已停止扫描。");
                    width=w; height=h;
                    result.putInt("size",size);
                } finally { SharedMemory.unmap(data); }
            }
        } else throw new IOException("不支持的操作。");
        return result;
    }

    @Override public Bundle call(String method,String arg,Bundle input) {
        if (Binder.getCallingUid()!=Process.myUid() || Build.VERSION.SDK_INT<30 || arg==null ||
                !arg.matches("[0-9a-f-]{36}") || input==null) throw new SecurityException();
        if (CLOSE.equals(method)) cancelled=arg;
        Bundle error=new Bundle();
        try {
            Context app=getContext().getApplicationContext();
            return DeviceBridge.OPERATIONS.submit(() -> perform(app,arg,method,input)).get(40,TimeUnit.SECONDS);
        } catch (Exception problem) {
            Throwable cause=problem instanceof ExecutionException ? problem.getCause() : problem;
            cancelled=arg;
            DeviceBridge.OPERATIONS.execute(() -> release(arg));
            error.putString("error",cause instanceof IOException && cause.getMessage()!=null ?
                    cause.getMessage() : "本机 ADB 连接中断，请重新连接。");
            return error;
        }
    }

    @Override public Cursor query(Uri u,String[] p,String s,String[] a,String o) { throw new UnsupportedOperationException(); }
    @Override public String getType(Uri u) { return null; }
    @Override public Uri insert(Uri u,ContentValues v) { throw new UnsupportedOperationException(); }
    @Override public int delete(Uri u,String s,String[] a) { throw new UnsupportedOperationException(); }
    @Override public int update(Uri u,ContentValues v,String s,String[] a) { throw new UnsupportedOperationException(); }
}
