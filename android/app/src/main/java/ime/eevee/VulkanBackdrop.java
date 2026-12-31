package ime.eevee;

import android.content.pm.ApplicationInfo;
import android.graphics.SurfaceTexture;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.view.Surface;
import android.view.TextureView;
import android.widget.FrameLayout;

/**
 * One optional native background, below the desktop's own canvas and icon views.
 * Only the renderer thread owns Vulkan resources. A single pending draw consumes
 * the most recent uniforms, never a backlog of desktop frames.
 */
final class VulkanBackdrop implements AutoCloseable, TextureView.SurfaceTextureListener {
    private final FrameLayout host;
    private final TextureView view;
    private final Runnable changed;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Handler worker;
    private final boolean softwareTest;
    private final String source;
    private int[] program; // Render thread only. Compiled once, also used on resize.
    private String diagnostic="";
    private final float[] uniforms = new float[16], snapshot = new float[16];
    private final Runnable draw = this::render;
    private boolean closed, ready, failed, starting, available;
    private volatile boolean showing;
    private volatile int generation;
    private float touchStart;
    // Protected by the uniforms lock.
    private boolean pending;
    // Worker thread only.
    private long renderer;
    private int rendererGeneration, busy;
    private boolean presented;

    private static native long openGlass(Surface surface, boolean softwareTest, int[] program);
    private static native int presentGlass(long handle, float[] frame);
    private static native void closeGlass(long handle);

    VulkanBackdrop(FrameLayout host, Runnable changed) {
        this(host,changed,false);
    }

    VulkanBackdrop(FrameLayout host, Runnable changed, boolean testWithSoftwareDevice) {
        this(host,changed,testWithSoftwareDevice,"");
    }

    VulkanBackdrop(FrameLayout host, Runnable changed, boolean testWithSoftwareDevice, String source) {
        this.source=source;
        softwareTest=testWithSoftwareDevice &&
                (host.getContext().getApplicationInfo().flags & ApplicationInfo.FLAG_DEBUGGABLE)!=0;
        this.host=host;
        this.changed=changed;
        view=new TextureView(host.getContext());
        view.setOpaque(false);
        view.setImportantForAccessibility(TextureView.IMPORTANT_FOR_ACCESSIBILITY_NO);
        view.setAlpha(0);
        view.setSurfaceTextureListener(this);
        HandlerThread thread=new HandlerThread("eevee-glass");
        thread.start();
        worker=new Handler(thread.getLooper());
        uniforms[8]=.8f;
        uniforms[9]=12;
        host.addView(view,0,new FrameLayout.LayoutParams(-1,-1));
    }

    boolean ready() { return ready; }
    boolean failed() { return failed; }
    String diagnostic() { return diagnostic; }
    boolean programmable() { return !source.isEmpty(); }

    void show(boolean visible) {
        if (closed || failed || visible==showing) return;
        showing=visible;
        // TextureView only creates its layer when drawn. Keep it drawable while
        // the current fallback is in front, until the first accepted present.
        view.setAlpha(visible ? ready ? 1f : .005f : 0f);
        if (visible) {
            if (view.isAttachedToWindow() && !view.isHardwareAccelerated()) {
                fail(generation);
                return;
            }
            start();
        }
    }

    void frame(float time, float x, float y, float tiltX, float tiltY, float beat, float quality, float[] data) {
        if (closed || failed) return;
        synchronized (uniforms) {
            uniforms[2]=time;
            uniforms[3]=beat;
            if (x>=0 && y>=0) {
                if (uniforms[10]==0 || Math.abs(x-uniforms[4])+Math.abs(y-uniforms[5])>.05f)
                    touchStart=time;
                uniforms[4]=x;
                uniforms[5]=y;
                uniforms[10]=1;
            } else {
                if (uniforms[10]>0) touchStart=time;
                uniforms[10]=0;
            }
            uniforms[6]=tiltX;
            uniforms[7]=tiltY;
            uniforms[8]=quality;
            System.arraycopy(data,0,uniforms,12,4);
            if (uniforms[10]>0 || uniforms[9]<12) uniforms[9]=Math.min(12,Math.max(0,time-touchStart));
        }
        if (showing && (starting || ready)) requestFrame();
    }

    private void requestFrame() {
        synchronized (uniforms) {
            if (pending) return;
            pending=true;
        }
        worker.post(draw);
    }

    private void start() {
        if (!showing || !available || starting || ready || failed || closed) return;
        SurfaceTexture texture=view.getSurfaceTexture();
        if (texture==null) return;
        starting=true;
        Surface surface=new Surface(texture);
        int id=generation;
        worker.post(()->{
            try {
                if (generation!=id) return;
                System.loadLibrary("eeveegraphics");
                if (programmable() && program==null) program=VulkanProgram.compile(source);
                if (generation!=id) return;
                renderer=openGlass(surface,softwareTest,program);
                rendererGeneration=id;
                busy=0;
                presented=false;
            } catch (IllegalArgumentException invalid) {
                String message="Vulkan 像素程序错误 · "+invalid.getMessage();
                main.post(()->{
                    if (closed || generation!=id) return;
                    diagnostic=message;
                    fail(id);
                });
                return;
            } catch (LinkageError | RuntimeException unavailable) {
                android.util.Log.w("EeveeGlass","Driver initialization unavailable",unavailable);
                renderer=0;
            } finally {
                surface.release();
            }
            if (renderer==0) main.post(()->fail(id));
            else requestFrame();
        });
    }

    private void render() {
        synchronized (uniforms) {
            pending=false;
            System.arraycopy(uniforms,0,snapshot,0,snapshot.length);
        }
        int id=rendererGeneration;
        if (renderer==0 || generation!=id || !showing) return;
        int result;
        try {
            result=presentGlass(renderer,snapshot);
        } catch (LinkageError | RuntimeException unavailable) {
            android.util.Log.w("EeveeGlass","Driver dispatch unavailable",unavailable);
            result=0;
        }
        if (result==2 && ++busy<60) return;
        busy=0;
        if (result!=1) {
            release();
            main.post(()->fail(id));
        } else if (!presented) {
            presented=true;
            main.post(()->{
                if (closed || generation!=id) return;
                starting=false;
                ready=true;
                if (showing) view.setAlpha(1);
                changed.run();
            });
        }
    }

    private void fail(int id) {
        if (closed || id!=generation || failed) return;
        failed=true;
        ready=starting=showing=false;
        view.setAlpha(0);
        changed.run();
    }

    private void release() {
        if (renderer!=0) closeGlass(renderer);
        renderer=0;
    }

    @Override public void onSurfaceTextureAvailable(SurfaceTexture texture, int width, int height) {
        if (closed || failed) return;
        available=true;
        // Scale the backdrop only. Keep Android labels, icons and hit targets at full resolution.
        float scale=Math.min(1f,1600f/Math.max(width,height));
        texture.setDefaultBufferSize(Math.max(1,Math.round(width*scale)), Math.max(1,Math.round(height*scale)));
        start();
    }

    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture texture,int width,int height) {
        if (closed || failed) return;
        reset();
        onSurfaceTextureAvailable(texture,width,height);
    }

    private void reset() {
        generation++;
        boolean wasReady=ready;
        ready=starting=available=false;
        worker.post(this::release);
        view.setAlpha(showing ? .005f : 0);
        if (wasReady && !closed) changed.run();
    }

    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture texture) {
        reset();
        // The old native surface may still be in use until the queued release.
        return !worker.post(texture::release);
    }

    @Override public void onSurfaceTextureUpdated(SurfaceTexture texture) {}

    @Override public void close() {
        if (closed) return;
        closed=true;
        showing=false;
        reset();
        host.removeView(view);
        worker.getLooper().quitSafely();
    }
}
