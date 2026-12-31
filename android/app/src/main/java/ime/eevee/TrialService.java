package ime.eevee;

import android.app.Presentation;
import android.app.Service;
import android.content.Intent;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.os.Build;
import android.os.Debug;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.Message;
import android.os.Messenger;
import android.os.RemoteException;
import android.os.SystemClock;
import android.view.WindowManager;
import android.webkit.WebView;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import ime.eevee.TrialReport.Mode;
import ime.eevee.TrialReport.Status;

/** Private, disposable WebView host. Its virtual display can only contain this trial.
 * The main process sends source but no work id, credentials, account, real input or grants. */
public final class TrialService extends Service {
    private static final int WIDTH=360, HEIGHT=680;
    private static final Pattern LINE=Pattern.compile("^第 (\\d{1,6}) 行");
    private static boolean configured;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final Messenger incoming=new Messenger(new Handler(Looper.getMainLooper(),this::accept));
    private Run active;

    @Override public void onCreate() {
        super.onCreate();
        if (!configured && Build.VERSION.SDK_INT>=28 && android.app.Application.getProcessName().endsWith(":trial")) {
            try {
                WebView.setDataDirectorySuffix("offline_trial");
                configured=true;
            } catch (RuntimeException unavailable) { /* Never reuse the regular WebView profile. */ }
        }
    }
    @Override public IBinder onBind(Intent ignored) { return incoming.getBinder(); }
    @Override public boolean onUnbind(Intent ignored) {
        if (active!=null) active.finish(null);
        return false;
    }
    @Override public void onDestroy() {
        if (active!=null) active.finish(null);
        super.onDestroy();
    }

    private boolean accept(Message msg) {
        if (msg.what!=1 || msg.replyTo==null || msg.arg1<0 || msg.arg1>=Mode.values().length) return true;
        if (active!=null) active.finish(Status.UNAVAILABLE);
        active=new Run(msg.replyTo,Mode.values()[msg.arg1]);
        active.start(TrialReport.readSource(msg.getData()));
        return true;
    }

    private final class Run {
        final Messenger caller;
        final Mode mode;
        final long start=SystemClock.uptimeMillis();
        final Handler timer=new Handler(Looper.getMainLooper());
        Presentation surface;
        ImageReader sink;
        VirtualDisplay display;
        CodeView html;
        CreativeView effect;
        boolean blocked, diverse, stopped, ending, empty, checkedAgain;
        long last;
        int frames, maxGap, startup, line, scenes;
        final DesktopPacket check=new DesktopPacket();
        final String sensors=new SensorFrame().json();

        Run(Messenger caller,Mode mode) { this.caller=caller; this.mode=mode; }
        void start(String source) {
            if (!configured || source.isEmpty() || source.length()>CodeBook.LIMIT) {
                finish(Status.UNAVAILABLE);
                return;
            }
            timer.postDelayed(()->finish(Status.TIMEOUT),10500);
            try {
                sink=ImageReader.newInstance(WIDTH,HEIGHT,PixelFormat.RGBA_8888,2);
                sink.setOnImageAvailableListener(this::frame,main);
                display=getSystemService(DisplayManager.class).createVirtualDisplay("伊布离线试运行",
                        WIDTH,HEIGHT,160,sink.getSurface(),DisplayManager.VIRTUAL_DISPLAY_FLAG_OWN_CONTENT_ONLY
                                |DisplayManager.VIRTUAL_DISPLAY_FLAG_PRESENTATION);
                if (display==null) { finish(Status.UNAVAILABLE); return; }
                surface=new Presentation(TrialService.this,display.getDisplay(),
                        android.R.style.Theme_Material_NoActionBar_Fullscreen);
                surface.getWindow().addFlags(WindowManager.LayoutParams.FLAG_HARDWARE_ACCELERATED
                        |WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
                if (mode==Mode.DRAW) {
                    CreativeProgram program=CreativeProgram.parse(source);
                    effect=new CreativeView(surface.getContext(),TaskBook.creative(program),false,this::error);
                    effect.asTrial();
                    surface.setContentView(effect);
                } else {
                    html=new CodeView(surface.getContext(),this::error,null);
                    html.trial(mode==Mode.DESKTOP,this::packet);
                    surface.setContentView(html);
                }
                surface.show();
                surface.getWindow().setLayout(-1,-1);
                if (html!=null) html.load(source,"{}");
                else { effect.setPaused(false); timer.post(this::awaitDrawing); }
            } catch (RuntimeException | IOException | LinkageError unavailable) { finish(Status.UNAVAILABLE); }
        }

        void frame(ImageReader reader) {
            if (stopped || reader!=sink) return;
            try (Image image=reader.acquireLatestImage()) {
                if (image==null || startup==0) return;
                long now=SystemClock.uptimeMillis();
                if (last!=0) maxGap=Math.max(maxGap,(int)(now-last));
                last=now;
                frames++;
                // A coarse, local flat-colour check. No pixel or screenshot leaves this callback.
                if (diverse) return;
                Image.Plane plane=image.getPlanes()[0];
                ByteBuffer data=plane.getBuffer();
                int base=data.getInt(0);
                for(int y=3;y<HEIGHT;y+=8) for(int x=3;x<WIDTH;x+=8) {
                    if (data.getInt(plane.getRowStride()*y+plane.getPixelStride()*x)!=base) {
                        diverse=true;
                        return;
                    }
                }
            } catch (RuntimeException discarded) { /* A compositor can release a buffer on teardown. */ }
        }

        void awaitDrawing() {
            if (stopped || ending) return;
            if (!effect.ready()) { timer.postDelayed(this::awaitDrawing,40); return; }
            beginSample();
            effect.touch(.45f,.45f,true,true);
            timer.postDelayed(()->effect.touch(.52f,.56f,false,false),180);
        }

        void beginSample() {
            if (startup!=0) return;
            startup=(int)Math.max(1,SystemClock.uptimeMillis()-start);
            if (mode==Mode.APP) {
                // A static page may already have rendered before its DOM-ready message arrived.
                // Invalidate once after mounting, without keeping a rendering loop alive.
                timer.postDelayed(()->{
                    if (!diverse) surface.getWindow().getDecorView().postInvalidateOnAnimation();
                },180);
            }
            timer.postDelayed(()->{
                if (html!=null) html.event('?', "");
                else end(Status.PASS);
            },900);
        }

        void packet(String msg) {
            if (stopped || ending || msg.isEmpty()) return;
            switch(msg.charAt(0)) {
                case 'R' -> {
                    if (startup!=0) return;
                    beginSample();
                    html.event('A',"[]");
                    html.event('M',"{\"status\":\"off\",\"level\":0,\"beat\":0,\"bass\":0,\"mid\":0,\"treble\":0}");
                    html.event('S',sensors);
                    if (mode==Mode.DESKTOP) scene();
                }
                case 'W','J' -> {
                    if (msg.charAt(0)=='W' && msg.startsWith("W{\"op\":\"log\"")) return;
                    blocked=true;
                    if (msg.charAt(0)=='J') try {
                        int id=new org.json.JSONObject(msg.substring(1)).getInt("id");
                        html.event('J',"{\"id\":"+id+",\"error\":\"离线试运行未授权此操作\"}");
                    } catch(org.json.JSONException ignored) {}
                }
                case 'E' -> error(msg.substring(1));
                case 'I' -> { if(mode==Mode.DESKTOP) sceneResponse(msg.substring(1)); }
                case '?' -> {
                    if (startup==0) return;
                    empty=msg.equals("?0");
                    // A slow first paint or an async mount is not sufficient evidence for a paid repair.
                    if (mode==Mode.APP && !blocked && !diverse && empty && !checkedAgain) {
                        checkedAgain=true;
                        timer.postDelayed(()->html.event('?',""),1200);
                        return;
                    }
                    if (mode==Mode.DESKTOP && scenes<3) {
                        timer.postDelayed(()->end(scenes<3?Status.TIMEOUT:Status.PASS),700);
                    } else end(Status.PASS);
                }
            }
        }

        void scene() {
            if (stopped || ending) return;
            boolean turn=scenes==1;
            html.event('I',(scenes+1)+":{\"time\":"+scenes*.1+",\"dt\":0.016,\"layer\":false,\"combined\":false,"
                    +"\"width\":360,\"height\":680,\"area\":{\"x\":0,\"y\":0,\"w\":360,\"h\":630},"
                    +"\"inherited\":false,\"searchBar\":null,\"widgets\":[],\"dockCount\":0,\"columns\":4,\"rows\":6,"
                    +"\"page\":0,\"pages\":2,\"paging\":"+turn+",\"pageOffset\":"+(turn?-180:0)+","
                    +"\"turn\":{\"direction\":"+(turn?1:0)+",\"target\":"+(turn?1:0)+",\"velocity\":"+(turn?1.2:0)
                    +",\"dragging\":"+turn+",\"demo\":false,\"progress\":"+(turn ? .5 : 0)+",\"active\":"+turn+"},"
                    +"\"pager\":{\"x\":0,\"y\":630,\"w\":360,\"h\":28,\"cy\":14,\"step\":20,\"page\":0,\"target\":1,"
                    +"\"count\":2,\"demo\":true,\"position\":0,\"progress\":0,\"activeX\":170,"
                    +"\"dots\":[{\"index\":0,\"x\":170,\"weight\":1},{\"index\":1,\"x\":190,\"weight\":0}]},"
                    +"\"revision\":1,\"sensors\":"+sensors+",\"touches\":[],\"gesture\":null,"
                    +"\"music\":{\"status\":\"off\",\"beat\":0,\"bass\":0,\"mid\":0,\"treble\":0,\"level\":0},"
                    +"\"tiltX\":0,\"tiltY\":0,\"shader\":"+DesktopShaders.state(false,false,false,"")+",\"icons\":["
                    +"{\"x\":45,\"y\":55,\"w\":90,\"h\":100,\"row\":0,\"col\":0},"
                    +"{\"x\":135,\"y\":55,\"w\":90,\"h\":100,\"row\":0,\"col\":1}]}");
        }

        void sceneResponse(String reply) {
            if (!reply.startsWith((scenes+1)+":")) return;
            try {
                String raw=reply.substring(2);
                if (!raw.equals("=") || scenes==0) {
                    if (raw.startsWith("!")) raw=raw.substring(1);
                    if (raw.startsWith("~")) raw=raw.substring(raw.indexOf('|')+1);
                    int n=check.start(raw,2);
                    for (int i=0;i<n;i++) check.next();
                    check.finish();
                }
                if (++scenes<3) timer.postDelayed(this::scene,80);
            } catch (org.json.JSONException | RuntimeException malformed) { end(Status.SCENE); }
        }

        void error(String reason) {
            if (stopped || ending) return;
            Matcher at=LINE.matcher(reason);
            if (at.find()) line=Integer.parseInt(at.group(1));
            if (reason.contains("运行超时") || reason.contains("启动超时")) end(Status.TIMEOUT);
            else if (reason.contains("WebView") || reason.contains("系统已回收") ||
                    reason.contains("不支持 WebGL") || reason.contains("无法创建")) end(Status.UNAVAILABLE);
            else if (reason.contains("离线试运行未授权")) end(Status.DEVICE);
            else if (reason.contains("ReferenceError") || reason.contains("is not defined")) end(Status.UNDEFINED);
            else if (reason.contains("TypeError")) end(Status.TYPE);
            else if (mode==Mode.DESKTOP) end(Status.SCENE);
            else if (mode==Mode.DRAW) end(Status.DRAW);
            else end(Status.SCRIPT);
        }

        void end(Status status) {
            if (stopped || ending) return;
            ending=true;
            timer.post(()->finish(status));
        }
        void finish(Status status) {
            if (stopped) return;
            stopped=true;
            timer.removeCallbacksAndMessages(null);
            if (active==this) active=null;
            int memory=0;
            if (status!=null && startup>0) try { memory=(int)(Debug.getPss()/1024); } catch(RuntimeException ignored) {}
            if (html!=null) try { html.close(); } catch (RuntimeException ignored) {}
            if (effect!=null) try { effect.release(); } catch (RuntimeException ignored) {}
            if (surface!=null) try { surface.dismiss(); } catch (RuntimeException ignored) {}
            if (display!=null) try { display.release(); } catch (RuntimeException ignored) {}
            if (sink!=null) try { sink.close(); } catch (RuntimeException ignored) {}
            if (status==null) return;
            // A rejected device request can cause secondary guest exceptions. Recheck them
            // with actual permission in preview instead of automatically paying for a rewrite.
            if (blocked && (status==Status.PASS || status.repairable)) status=Status.DEVICE;
            if (status==Status.PASS && mode!=Mode.DESKTOP && frames==0) status=Status.NO_FRAME;
            if (status==Status.PASS && mode==Mode.APP && !diverse && empty) status=Status.EMPTY;
            if (status==Status.PASS && mode!=Mode.DESKTOP && !diverse && frames>0) status=Status.FLAT;
            Message response=Message.obtain(null,2,status.ordinal(),0);
            response.getData().putInt("line",line);
            response.getData().putInt("frames",frames);
            response.getData().putInt("startup",startup);
            response.getData().putInt("gap",maxGap);
            response.getData().putInt("pss",memory);
            try { caller.send(response); } catch(RemoteException ignored) {}
        }
    }
}
