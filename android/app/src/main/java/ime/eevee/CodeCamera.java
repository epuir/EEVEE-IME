package ime.eevee;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.ImageFormat;
import android.graphics.SurfaceTexture;
import android.hardware.camera2.*;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.hardware.display.DisplayManager;
import android.media.Image;
import android.media.ImageReader;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.util.Range;
import android.util.Size;
import android.view.Display;
import android.view.Surface;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;
import java.io.OutputStream;
import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.List;
import java.util.function.Consumer;

/** Foreground Camera2 session. The page never receives a device, an output path or an Android object. */
final class CodeCamera {
    private final Context app;
    private final Handler main=new Handler(Looper.getMainLooper());
    private final Consumer<String> frames, failure;
    private Session active;
    private volatile boolean vision;
    private Consumer<JSONObject> events;
    private String selectedId;
    private JSONObject preview;
    private boolean samples;
    boolean videoAudio;
    java.util.function.BooleanSupplier demand=()->true;

    CodeCamera(Context context, Consumer<String> frames, Consumer<String> failure) {
        app=context.getApplicationContext();
        this.frames=frames;
        this.failure=failure;
    }

    static List<String> lenses(Context c,boolean front) {
        List<String> ids=new ArrayList<>();
        try {
            CameraManager manager=c.getSystemService(CameraManager.class);
            if(manager!=null)for(String id:manager.getCameraIdList()) {
                CameraCharacteristics info=manager.getCameraCharacteristics(id);
                Integer facing=info.get(CameraCharacteristics.LENS_FACING);
                if(facing==null || (front ? facing!=CameraCharacteristics.LENS_FACING_FRONT :
                        facing!=CameraCharacteristics.LENS_FACING_BACK && facing!=CameraCharacteristics.LENS_FACING_EXTERNAL))continue;
                StreamConfigurationMap map=info.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
                if(map!=null && (map.getOutputSizes(ImageFormat.YUV_420_888)!=null ||
                        map.getOutputSizes(SurfaceTexture.class)!=null))ids.add(id);
            }
        } catch(CameraAccessException | RuntimeException ignored) { }
        return ids;
    }

    static boolean available(Context c,boolean front) { return !lenses(c,front).isEmpty(); }
    void setVision(boolean enabled) { vision=enabled; }
    void configure(String id, JSONObject options, boolean wantFrames, Consumer<JSONObject> listener) {
        selectedId=id;
        preview=options;
        samples=wantFrames;
        events=listener;
    }

    void start(boolean front) { start(front,null); }
    void start(boolean front, SurfaceTexture texture) {
        stop();
        Session s=new Session(front,texture);
        active=s;
        s.thread.start();
        s.worker=new Handler(s.thread.getLooper());
        s.worker.post(s::open);
        main.postDelayed(s.timeout,10000);
    }

    void command(String op, JSONObject arg) {
        Session s=active;
        if(s!=null) s.worker.post(()->s.action(op,arg));
    }

    void geometryChanged() {
        Session s=active;
        if(s!=null) s.worker.post(s.checkRotation);
    }

    void stop() {
        Session s=active;
        active=null;
        if(s!=null) {
            s.stopped=true;
            main.removeCallbacks(s.timeout);
            s.worker.postAtFrontOfQueue(s::release);
        }
    }

    static int rotation(int sensor,int displayDegrees,boolean front) {
        return (sensor+(front?displayDegrees:-displayDegrees)+360)%360;
    }

    static double[] focus(double x,double y,int turn,boolean front) {
        if(front)x=1-x;
        return switch(turn) {
            case 90 -> new double[]{y,1-x};
            case 180 -> new double[]{1-x,1-y};
            case 270 -> new double[]{1-y,x};
            default -> new double[]{x,y};
        };
    }

    private final class Session implements DisplayManager.DisplayListener {
        final boolean front;
        final SurfaceTexture texture;
        final HandlerThread thread=new HandlerThread("EEVEE-Camera");
        final HandlerThread processing=new HandlerThread("EEVEE-Analysis");
        final CameraFrames converter=new CameraFrames(app);
        final Runnable timeout=()->fail("没有收到相机画面，请检查系统相机开关或重试");
        final Runnable shotTimeout=()->recover("相机长时间未返回成片，请重试或选择较小的尺寸");
        volatile boolean stopped, waiting;
        volatile ImageReader analysis;
        Handler worker, analyzer;
        Display display;
        DisplayManager screens;
        int lastRotation;
        CameraDevice device;
        CameraCharacteristics info;
        CameraSpecs spec;
        CameraControls controls;
        Surface view;
        CameraCaptureSession stream;
        ImageReader still, standby;
        boolean noStandby, stillOnly, fullPixelMode;
        Image pending;
        TotalCaptureResult result;
        CameraMovie movie;
        boolean raw, ready, retrying;
        int token, requestedFps=30, shotTurn;
        Size size, stillSize;
        Range<Integer> rate;
        String id;

        Session(boolean front, SurfaceTexture texture) { this.front=front; this.texture=texture; }
        int turn() { return rotation(spec.sensor, display==null?0:display.getRotation()*90,front); }
        @Override public void onDisplayAdded(int id) { }
        @Override public void onDisplayRemoved(int id) { }
        final Runnable checkRotation=()->{
            if(!stopped && ready && display!=null && display.getRotation()!=lastRotation)publish("ready","");
        };
        @Override public void onDisplayChanged(int id) {
            if(stopped || display==null || display.getDisplayId()!=id)return;
            // A display event may arrive before this process has received its new configuration.
            // Recheck after it settles, including 180-degree turns that keep the same bounds.
            checkRotation.run();
            worker.removeCallbacks(checkRotation);
            worker.postDelayed(checkRotation,250);
        }

        void publish(String kind,String message) {
            if(events==null || stopped)return;
            try {
                int rotation=display==null?0:display.getRotation();
                if("ready".equals(kind))lastRotation=rotation;
                int angle=rotation(spec.sensor,rotation*90,front);
                JSONObject data=new JSONObject().put("event",kind).put("message",message)
                        .put("front",front).put("lens",id).put("native",view!=null).put("audio",videoAudio)
                        .put("recording",movie!=null && movie.started)
                        .put("width",angle%180==0?size.getWidth():size.getHeight())
                        .put("height",angle%180==0?size.getHeight():size.getWidth())
                        .put("fpsMax",rate==null?0:rate.getUpper());
                if(movie!=null)data.put("videoSize",movie.size.toString()).put("videoFps",movie.fps);
                if(stillSize!=null)data.put("photoSize",stillSize.toString());
                if("ready".equals(kind))data.put("caps",spec.capabilities(controls));
                main.post(()->{ if(active==this && !stopped)events.accept(data); });
            } catch(JSONException invalid) { fail("相机参数读取失败"); }
        }
        void fail(String reason) {
            main.post(()->{ if(active==this) { stop(); failure.accept(reason); } });
        }

        @SuppressLint("MissingPermission")
        void open() {
            if(stopped)return;
            try {
                CameraManager mgr=app.getSystemService(CameraManager.class);
                List<String> ids=lenses(app,front);
                if(mgr==null || ids.isEmpty() || selectedId!=null && !ids.contains(selectedId)) {
                    fail("没有可用的所选镜头"); return;
                }
                if(!Signal.CAMERA.granted(app)) { fail("请先允许使用相机"); return; }
                id=selectedId==null?ids.get(0):selectedId;
                info=mgr.getCameraCharacteristics(id);
                spec=new CameraSpecs(info);
                controls=new CameraControls(info);
                screens=app.getSystemService(DisplayManager.class);
                display=screens.getDisplay(Display.DEFAULT_DISPLAY);
                if(texture!=null) {
                    lastRotation=display==null?0:display.getRotation();
                    screens.registerDisplayListener(this,worker);
                    if(preview!=null) {
                        size=CameraSpecs.exact(spec.preview,preview.optString("size"));
                        requestedFps=Math.max(1,Math.min(1000,preview.optInt("fps",30)));
                    }
                    if(size==null)size=CameraSpecs.pick(spec.preview,1920,4.0/3);
                    if(size==null) { fail("没有可用的原生预览尺寸");return; }
                    texture.setDefaultBufferSize(size.getWidth(),size.getHeight());
                    view=new Surface(texture);
                }
                if(view==null || vision || samples) {
                    Size sample=CameraSpecs.pick(spec.yuv,view!=null || events==null?640:1280,
                            view==null?4.0/3:(double)size.getWidth()/size.getHeight());
                    if(sample!=null) {
                        if(view==null)size=sample;
                        processing.start();
                        analyzer=new Handler(processing.getLooper());
                        createReader(sample);
                    }
                }
                if(size==null) { fail("此镜头仅支持原生预览");return; }
                mgr.openCamera(id,new CameraDevice.StateCallback() {
                    @Override public void onOpened(CameraDevice camera) {
                        if(stopped || !worker.post(()->{
                            if(stopped)camera.close();
                            else { device=camera; rebuild(); }
                        }))camera.close();
                    }
                    @Override public void onDisconnected(CameraDevice camera) {
                        camera.close();fail("相机连接已中断");
                    }
                    @Override public void onError(CameraDevice camera,int error) {
                        camera.close();fail("无法打开相机，请检查权限、系统开关或其他应用占用");
                    }
                },main);
            } catch(CameraAccessException | RuntimeException e) { fail("相机暂不可用，请检查权限和镜头"); }
        }

        void createReader(Size s) {
            analysis=ImageReader.newInstance(s.getWidth(),s.getHeight(),ImageFormat.YUV_420_888,3);
            analysis.setOnImageAvailableListener(this::sample,analyzer);
        }

        void closeReader() {
            ImageReader old=analysis;
            analysis=null;
            if(old!=null)analyzer.post(old::close);
        }

        void sample(ImageReader source) {
            if(stopped || source!=analysis)return;
            try(Image image=source.acquireLatestImage()) {
                if(image==null || waiting || stopped || !demand.getAsBoolean())return;
                String packet=converter.packet(image,turn(),front,vision);
                waiting=true;
                main.post(()->{
                    waiting=false;
                    if(!stopped && source==analysis)frames.accept(packet);
                });
            } catch(RuntimeException | JSONException ex) {
                if(!stopped && source==analysis)fail("无法处理相机画面");
            }
        }

        List<Surface> continuous() {
            List<Surface> result=new ArrayList<>();
            if(view!=null)result.add(view);
            if(analysis!=null && (view==null || still==null && movie==null))result.add(analysis.getSurface());
            if(movie!=null)result.add(movie.surface);
            return result;
        }

        void closeSession() {
            token++;
            if(standby!=null && standby!=still)standby.close();
            standby=null;
            ready=false;
            if(stream!=null) {
                try { stream.close(); } catch(RuntimeException ignored) { }
                stream=null;
            }
        }

        @SuppressWarnings("deprecation")
        void rebuild() {
            if(stopped)return;
            closeSession();
            int current=token;
            try {
                List<Surface> surfaces=stillOnly?new ArrayList<>():continuous();
                if(still!=null)surfaces.add(still.getSurface());
                // Keep the common JPEG output attached for an immediate shutter. With a large
                // sensor or a slow JPEG stall stream allocate it only for the actual exposure.
                else if(!noStandby && movie==null && analysis==null && !spec.jpeg.isEmpty()
                        && !spec.extraJpeg.contains(spec.jpeg.get(0)) && CameraSpecs.area(spec.jpeg.get(0))<=16_000_000L) {
                    standby=photoReader(spec.jpeg.get(0),false);
                    surfaces.add(standby.getSurface());
                }
                device.createCaptureSession(surfaces,new CameraCaptureSession.StateCallback() {
                    @Override public void onConfigured(CameraCaptureSession session) {
                        if(stopped || current!=token) { session.close(); return; }
                        stream=session;
                        try {
                            if(!stillOnly)repeat();
                            if(still!=null) { take(); return; }
                            if(movie!=null)movie.start();
                            ready=true;
                            main.removeCallbacks(timeout);
                            publish("ready",movie!=null?(videoAudio?"正在录像 · 收音中":"正在录像 · 无声"):"");
                        } catch(CameraAccessException | RuntimeException ex) { rejected(); }
                    }
                    @Override public void onConfigureFailed(CameraCaptureSession session) {
                        session.close();
                        if(!stopped && current==token)rejected();
                    }
                },worker);
            } catch(CameraAccessException | RuntimeException error) { rejected(); }
        }

        void rejected() {
            if(standby!=null && still==null) {
                noStandby=true;
                rebuild();
                return;
            }
            if(still!=null && !stillOnly) {
                stillOnly=true;
                rebuild();
                return;
            }
            if(still!=null || movie!=null) { recover("当前镜头不支持这组输出，请改用较小尺寸或帧率");return; }
            if(view!=null && analysis!=null) {
                closeReader();
                publish("error","该镜头无法同时提供分析帧，已保留取景");
                rebuild();return;
            }
            if(!retrying) {
                retrying=true;
                controls=new CameraControls(info);
                requestedFps=30;
                if(view!=null) {
                    size=CameraSpecs.pick(spec.preview,1280,16.0/9);
                    texture.setDefaultBufferSize(size.getWidth(),size.getHeight());
                } else {
                    closeReader();
                    size=CameraSpecs.pick(spec.yuv,640,4.0/3);
                    createReader(size);
                }
                publish("error","已切换到兼容预览");
                rebuild();return;
            }
            fail("当前镜头不支持此预览配置");
        }

        void repeat() throws CameraAccessException {
            CaptureRequest.Builder b=device.createCaptureRequest(movie==null?CameraDevice.TEMPLATE_PREVIEW:CameraDevice.TEMPLATE_RECORD);
            for(Surface s:continuous())b.addTarget(s);
            controls.apply(b,false);
            rate=movie!=null?spec.rate(movie.fps,movie.size,true):view==null?null:spec.rate(requestedFps,size,false);
            if(rate!=null)b.set(CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE,rate);
            stream.setRepeatingRequest(b.build(),null,worker);
            if(controls.triggerFocus()) {
                b.set(CaptureRequest.CONTROL_AF_TRIGGER,CaptureRequest.CONTROL_AF_TRIGGER_START);
                stream.capture(b.build(),null,worker);
            }
        }

        void action(String op, JSONObject arg) {
            if(stopped)return;
            if(!ready) { if(size!=null)publish("error","相机正在准备，请稍后再试"); return; }
            try {
                switch(op) {
                    case "set" -> {
                        if(arg.has("focusX") && arg.has("focusY")) {
                            double[] point=focus(arg.optDouble("focusX",.5),arg.optDouble("focusY",.5),turn(),front);
                            android.graphics.Rect rect=info.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE);
                            if(rect!=null && rect.height()>0) {
                                double crop=((double)size.getWidth()/size.getHeight())/((double)rect.width()/rect.height());
                                if(crop<1)point[0]=.5+(point[0]-.5)*crop;
                                else point[1]=.5+(point[1]-.5)/crop;
                            }
                            arg.put("focusX",point[0]).put("focusY",point[1]);
                        }
                        controls.update(arg);
                        repeat();
                    }
                    case "photo" -> {
                        if(movie!=null) { publish("error","请先停止录像");return; }
                        raw="raw".equals(arg.optString("format"));
                        List<Size> choices=raw?spec.raw:spec.jpeg;
                        stillSize=arg.optString("size").isEmpty() && !choices.isEmpty()?choices.get(0)
                                :CameraSpecs.exact(choices,arg.optString("size"));
                        if(stillSize==null) { publish("error","镜头不支持所选照片格式或尺寸");return; }
                        shotTurn=turn();
                        // Do not mix maximum-resolution outputs with the normal preview stream.
                        fullPixelMode=(raw?spec.extraRaw:spec.extraJpeg).contains(stillSize);
                        stillOnly=fullPixelMode;
                        worker.postDelayed(shotTimeout,20000+controls.exposureMillis()*2);
                        if(!raw && standby!=null && stillSize.equals(spec.jpeg.get(0))) {
                            ready=false;
                            still=standby;
                            take();
                        } else {
                            still=photoReader(stillSize,raw);
                            rebuild();
                        }
                    }
                    case "record" -> {
                        if(movie!=null) return;
                        Size output=arg.optString("size").isEmpty()?CameraSpecs.pick(spec.video,1920,16.0/9)
                                :CameraSpecs.exact(spec.video,arg.optString("size"));
                        if(output==null) { publish("error","此镜头不支持所选录像尺寸");return; }
                        int fps=Math.max(1,Math.min(1000,arg.optInt("fps",30)));
                        Range<Integer> supported=spec.rate(fps,output,true);
                        if(supported!=null)fps=supported.getUpper();
                        if(videoAudio && !Signal.MIC.granted(app)) { publish("error","麦克风未获授权，请在设备中重新选择");return; }
                        movie=new CameraMovie(app,output,fps,turn(),videoAudio,()->{
                            if(!stopped && movie!=null)recover("录像编码失败，已删除不完整文件");
                        });
                        rebuild();
                    }
                    case "stop" -> {
                        if(movie!=null) {
                            closeSession();
                            finishMovie(true);
                            rebuild();
                        }
                    }
                }
            } catch(CameraAccessException | JSONException | IOException | RuntimeException error) {
                if("set".equals(op)) {
                    controls=new CameraControls(info);
                    try { repeat(); }
                    catch(CameraAccessException | RuntimeException bad) { rejected();return; }
                    publish("error","镜头拒绝参数，已恢复自动模式");
                } else recover("无法完成拍摄，请检查可用空间或改用其他尺寸");
            }
        }

        ImageReader photoReader(Size requested,boolean dng) {
            ImageReader reader=ImageReader.newInstance(requested.getWidth(),requested.getHeight(),
                    dng?ImageFormat.RAW_SENSOR:ImageFormat.JPEG,1);
            reader.setOnImageAvailableListener(source->{
                if(stopped || source!=still || pending!=null)return;
                try { pending=source.acquireNextImage(); saveIfReady(); }
                catch(RuntimeException bad) { recover("照片读取失败"); }
            },worker);
            return reader;
        }

        void take() throws CameraAccessException {
            CaptureRequest.Builder b=device.createCaptureRequest(CameraDevice.TEMPLATE_STILL_CAPTURE);
            b.addTarget(still.getSurface());
            if(android.os.Build.VERSION.SDK_INT>=31 && fullPixelMode)
                b.set(CaptureRequest.SENSOR_PIXEL_MODE,CaptureRequest.SENSOR_PIXEL_MODE_MAXIMUM_RESOLUTION);
            controls.apply(b,true);
            if(!raw) {
                b.set(CaptureRequest.JPEG_ORIENTATION,shotTurn);
                b.set(CaptureRequest.JPEG_QUALITY,(byte)98);
            }
            stream.capture(b.build(),new CameraCaptureSession.CaptureCallback() {
                @Override public void onCaptureCompleted(CameraCaptureSession s,CaptureRequest request,TotalCaptureResult r) {
                    if(stopped || s!=stream)return;
                    result=r;
                    saveIfReady();
                }
                @Override public void onCaptureFailed(CameraCaptureSession s,CaptureRequest req,CaptureFailure failure) {
                    if(!stopped && s==stream)recover("镜头拍摄失败，已返回预览");
                }
            },worker);
        }

        void saveIfReady() {
            if(pending==null || result==null || stopped)return;
            worker.removeCallbacks(shotTimeout);
            try(CameraFiles file=new CameraFiles(app,raw?"dng":"jpg")) {
                try(OutputStream out=file.stream()) {
                    if(raw) {
                        try(DngCreator writer=new DngCreator(info,result)) {
                            writer.setOrientation(switch(shotTurn){case 90->6;case 180->3;case 270->8;default->1;});
                            writer.writeImage(out,pending);
                        }
                    } else {
                        ByteBuffer jpeg=pending.getPlanes()[0].getBuffer();
                        byte[] chunk=new byte[65536];
                        while(jpeg.hasRemaining()) {
                            int n=Math.min(jpeg.remaining(),chunk.length);
                            jpeg.get(chunk,0,n);out.write(chunk,0,n);
                        }
                    }
                }
                file.publish();
                publish("saved",(CameraFiles.PUBLIC?"原片已保存到 "+CameraFiles.ALBUM+"/":"原片已存入伊布专属目录/")+file.name+" · "+stillSize);
            } catch(IOException | RuntimeException invalid) { publish("error","无法写入照片，请检查存储空间"); }
            if(still==standby) {
                clearShot();
                ready=true;
                publish("ready","");
            } else {
                closeSession();
                clearShot();
                rebuild();
            }
        }

        void clearShot() {
            stillOnly=fullPixelMode=false;
            worker.removeCallbacks(shotTimeout);
            if(pending!=null)pending.close();
            pending=null;
            result=null;
            if(still!=null && still!=standby)still.close();
            still=null;
            stillSize=null;
        }

        void finishMovie(boolean keep) {
            if(movie==null)return;
            CameraMovie old=movie;
            movie=null;
            boolean saved=old.finish(keep);
            if(keep)publish(saved?"saved":"error",saved?"已保存 "+old.size+" · "+old.output.name:
                    "录像未保存，时长过短或编码失败");
        }

        void recover(String message) {
            if(stopped)return;
            closeSession();
            clearShot();
            finishMovie(false);
            publish("error",message);
            rebuild();
        }

        void release() {
            try {
                if(screens!=null && texture!=null)screens.unregisterDisplayListener(this);
                closeSession();
                finishMovie(true);
                clearShot();
                if(device!=null)device.close();
                if(view!=null)view.release();
                closeReader();
                if(analyzer!=null) {
                    analyzer.post(converter::close);
                    processing.quitSafely();
                }
            } finally { thread.quitSafely(); }
        }
    }
}
