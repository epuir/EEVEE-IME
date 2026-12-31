package ime.eevee;

import android.annotation.TargetApi;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.RenderEffect;
import android.graphics.RuntimeShader;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewTreeObserver;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.regex.Pattern;

/** One sandbox's GPU programs. The only texture binding is the sheet being drawn.
 * No bitmap, widget data, native handle or readback channel enters the WebView. */
final class DesktopShaders implements AutoCloseable, ViewTreeObserver.OnPreDrawListener {
    private static final ExecutorService COMPILER = Executors.newSingleThreadExecutor(r -> {
        Thread thread = new Thread(r,"eevee-agsl");
        thread.setPriority(Thread.NORM_PRIORITY-1);
        return thread;
    });
    private static final Pattern RESTRICTED = Pattern.compile(
            "\\b(?:uniform|layout|for|while|do|discard)\\b|#|\\x00");
    private static final String HEADER = """
            uniform float2 uSize, uTouch, uTilt;
            uniform float uTime, uProgress, uPosition, uDirection, uIncoming, uQuality;
            uniform float4 uMusic, uData;
            """;
    private final LauncherGrid grid;
    private final FrameLayout host;
    private final Runnable changed;
    private final float[] data = new float[4], music = new float[4];
    private float touchX=-1, touchY=-1, tiltX, tiltY, time;
    private long tick, lastDraw = -1;
    private float lastOffset;
    private View front, neighbour, sky;
    private boolean closed, enabled, always;
    private String status;
    String warning="";
    private Program compiled;
    private VulkanBackdrop backdrop;
    private boolean selected;
    private float quality=1;
    private final long started=SystemClock.uptimeMillis();

    static boolean supported(View view) {
        return Build.VERSION.SDK_INT>=33 && view.isHardwareAccelerated();
    }

    DesktopShaders(FrameLayout host, LauncherGrid grid, String raw, Runnable changed) {
        this.host=host;
        this.grid=grid;
        this.changed=changed;
        boolean liquid=false;
        String source="";
        try {
            JSONObject spec=new JSONObject(raw);
            liquid="liquid".equals(spec.optString("backdrop"));
            source=spec.optString("vulkan","");
        } catch (JSONException ignored) { /* The compiler reports invalid configuration below. */ }
        if ((liquid || !source.isEmpty()) && host.isHardwareAccelerated()) {
            try {
                backdrop=new VulkanBackdrop(host,()->host.post(this::refresh),false,source);
            } catch (RuntimeException | LinkageError missing) {
                backdrop=null; // Optional native device or driver unavailable.
            }
        }
        if (!supported(host)) {
            warning=backdrop!=null ? "" : "AGSL 需要 Android 13 及以上版本和硬件加速，作品仍可使用画布和原生动画。";
            status=state(false,false,false,warning);
            return;
        }
        status=state(true,false,false,"");
        Handler main = new Handler(Looper.getMainLooper());
        COMPILER.execute(() -> {
            try {
                JSONObject spec=new JSONObject(raw);
                String background=spec.getString("background"), page=spec.getString("page");
                Program result=new Program(background,page);
                boolean persistent=spec.optBoolean("always");
                main.post(()->ready(result,persistent));
            } catch (RuntimeException | JSONException invalid) {
                main.post(()->problem("着色器配置无效"));
            }
        });
    }

    static String state(boolean supported, boolean background, boolean page, String error) {
        return "{\"supported\":"+supported+",\"background\":"+background+",\"page\":"+page+
                ",\"error\":"+JSONObject.quote(error)+"}";
    }

    String status() { return status; }
    boolean page() { return compiled!=null && compiled.page!=null && compiled.next!=null; }
    boolean background() { return sky!=null || backdrop!=null && !backdrop.failed(); }

    boolean vulkan() { return backdrop!=null && backdrop.ready() && !backdrop.failed(); }

    boolean programmable() { return backdrop!=null && backdrop.programmable(); }

    boolean visibleBackground() { return selected && (vulkan() || sky!=null); }

    private void refresh() {
        if (closed) return;
        if (backdrop!=null && !backdrop.diagnostic().isEmpty()) warning=backdrop.diagnostic();
        boolean vk=vulkan();
        String state=state(supported(host),sky!=null || vk,page(),warning);
        status=state.substring(0,state.length()-1)+",\"vulkan\":"+vk+"}";
        showSky(selected);
        changed.run();
    }

    @TargetApi(33)
    private void ready(Program result, boolean persistent) {
        if (closed) return;
        compiled=result;
        always=persistent;
        if (compiled.background!=null) {
            sky=new View(host.getContext()) {
                @Override protected void onDraw(Canvas canvas) {
                    if (closed || compiled==null || !canvas.isHardwareAccelerated()) return;
                    try {
                        compiled.drawSky(DesktopShaders.this,canvas,this);
                    } catch (RuntimeException invalid) {
                        post(()->problem("背景着色器绘制失败"));
                    }
                }
            };
            sky.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            sky.setVisibility(View.INVISIBLE);
            host.addView(sky,0,new FrameLayout.LayoutParams(-1,-1));
        }
        warning=result.error;
        refresh();
    }

    private void problem(String message) {
        if (closed) return;
        release();
        warning=message;
        refresh();
    }

    void showSky(boolean visible) {
        if (backdrop!=null && selected!=visible) backdrop.show(visible);
        selected=visible;
        if (sky!=null) sky.setVisibility(visible && (backdrop==null || !backdrop.ready() || backdrop.failed())
                ? View.VISIBLE : View.INVISIBLE);
    }

    void pages(boolean value) {
        if (enabled==value) return;
        enabled=value;
        ViewTreeObserver observer=grid.getViewTreeObserver();
        if (value) {
            lastDraw=-1;
            observer.addOnPreDrawListener(this);
            grid.invalidate();
        } else {
            if (observer.isAlive()) observer.removeOnPreDrawListener(this);
            clearFaces();
        }
    }

    void pointer(float x, float y) { touchX=x; touchY=y; }

    void uniforms(JSONArray values) throws JSONException {
        if (values.length()!=4) throw new JSONException("uniforms");
        for (int i=0;i<4;i++) data[i]=DesktopEngine.bounded(values,i,1,-10000,10000);
    }

    private String lastMusic;
    void frame(long now, float tx, float ty, String sample, float fidelity) {
        if (closed || compiled==null && backdrop==null) return;
        quality=fidelity;
        tick=now;
        time=(SystemClock.uptimeMillis()-started)*.001f;
        tiltX=tx;
        tiltY=ty;
        if (!sample.equals(lastMusic)) {
            lastMusic=sample;
            try {
                JSONObject m=new JSONObject(sample);
                music[0]=band(m,"level"); music[1]=band(m,"bass");
                music[2]=band(m,"mid"); music[3]=band(m,"beat");
            } catch (JSONException ignored) { java.util.Arrays.fill(music,0); }
        }
        if (selected && backdrop!=null && !backdrop.failed())
            backdrop.frame(time,touchX,touchY,tx,ty,music[3],quality,data);
        if (sky!=null && sky.getVisibility()==View.VISIBLE) sky.invalidate();
        if (enabled && (always || grid.paging())) grid.invalidate();
    }

    private static float band(JSONObject m, String key) {
        float v=(float)m.optDouble(key,0);
        return Float.isFinite(v)?Math.max(0,Math.min(1,v)):0;
    }

    private void clearFaces() {
        if (Build.VERSION.SDK_INT>=33) {
            if (front!=null) front.setRenderEffect(null);
            if (neighbour!=null) neighbour.setRenderEffect(null);
        }
        front=neighbour=null;
    }

    @Override public boolean onPreDraw() {
        if (Build.VERSION.SDK_INT<33 || closed || !enabled || !page()) return true;
        int direction=grid.turnDirection();
        View a=grid.turnFace(false), b=direction==0?null:grid.turnFace(true);
        if (grid.arranging() || !always && direction==0) {
            clearFaces();
            return true;
        }
        if (a.getWidth()==0 || a.getHeight()==0) return true;
        if (a==front && b==neighbour && lastDraw==tick && lastOffset==grid.pageOffset()) return true;
        if (a!=front || b!=neighbour) clearFaces();
        lastDraw=tick;
        lastOffset=grid.pageOffset();
        front=a;
        neighbour=b;
        try {
            compiled.apply(this,a,false);
            if (b!=null && b.getWidth()>0 && b.getHeight()>0) compiled.apply(this,b,true);
        } catch (RuntimeException invalid) {
            problem("页面着色器绘制失败");
        }
        return true;
    }

    private void release() {
        pages(false);
        if (sky!=null) host.removeView(sky);
        sky=null;
        compiled=null;
    }

    @Override public void close() {
        closed=true;
        if (backdrop!=null) { backdrop.close(); backdrop=null; }
        release();
    }

    // Isolate Android 13 classes so older runtimes can load the launcher normally.
    @TargetApi(33)
    private static final class Program {
        private final RuntimeShader background, page, next;
        private final Paint paint=new Paint();
        private String error="";

        Program(String sky, String content) {
            background=compile(sky,false);
            page=compile(content,true);
            // Each face has independent uniforms and its own content binding.
            next=page==null?null:compile(content,true);
        }

        private RuntimeShader compile(String source, boolean sheet) {
            if (source.isEmpty()) return null;
            try {
                if (source.length()>6000 || RESTRICTED.matcher(source).find())
                    throw new IllegalArgumentException("请精简源码，使用内置变量并展开循环");
                if (!sheet) return new RuntimeShader(HEADER+source);
                // The grid allows icon shadows outside child bounds. RenderEffect can
                // therefore request pixels beyond the sheet, including its neighbour.
                // Keep both the evaluation domain and premultiplied output bounded.
                return new RuntimeShader(HEADER+"uniform shader content;\n"+
                        source.replaceAll("\\bmain\\b","eePagePixel")+"\n"+"""
                        half4 main(float2 p) {
                            if (p.x<0.0 || p.y<0.0 || p.x>=uSize.x || p.y>=uSize.y) return half4(0.0);
                            half4 c=eePagePixel(p);
                            half a=clamp(c.a,0.0,1.0);
                            return half4(clamp(c.rgb,half3(0.0),half3(a)),a);
                        }
                        """);
            } catch (RuntimeException invalid) {
                String why=String.valueOf(invalid.getMessage());
                if (error.isEmpty()) error=(sheet?"页面 · ":"背景 · ")+why.substring(0,Math.min(160,why.length()));
                return null;
            }
        }

        private void bind(DesktopShaders s, RuntimeShader shader, View v, boolean incoming) {
            float d=s.grid.turnDirection(), p=s.grid.turnProgress();
            shader.setFloatUniform("uSize",v.getWidth(),v.getHeight());
            shader.setFloatUniform("uTime",s.time);
            shader.setFloatUniform("uQuality",s.quality);
            shader.setFloatUniform("uProgress",p);
            shader.setFloatUniform("uPosition",d*((incoming?1:0)-p));
            shader.setFloatUniform("uDirection",d);
            shader.setFloatUniform("uIncoming",incoming?1:0);
            shader.setFloatUniform("uTouch",s.touchX,s.touchY);
            shader.setFloatUniform("uTilt",s.tiltX,s.tiltY);
            shader.setFloatUniform("uMusic",s.music);
            shader.setFloatUniform("uData",s.data);
        }

        void drawSky(DesktopShaders s,Canvas canvas,View v) {
            bind(s,background,v,false);
            paint.setShader(background);
            canvas.drawRect(0,0,v.getWidth(),v.getHeight(),paint);
        }

        void apply(DesktopShaders s,View face,boolean incoming) {
            RuntimeShader shader=incoming?next:page;
            bind(s,shader,face,incoming);
            face.setRenderEffect(RenderEffect.createRuntimeShaderEffect(shader,"content"));
        }
    }
}
