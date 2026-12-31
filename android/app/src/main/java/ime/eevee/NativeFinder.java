package ime.eevee;

import android.graphics.ColorMatrixColorFilter;
import android.graphics.Matrix;
import android.graphics.Paint;
import android.graphics.SurfaceTexture;
import android.view.TextureView;
import android.widget.FrameLayout;
import org.json.JSONArray;
import org.json.JSONObject;

/** A hardware texture under the transparent, isolated app. Coordinates are fractions of its viewport. */
@android.annotation.SuppressLint({"ViewConstructor","RtlHardcoded"}) // HTML viewport coordinates always start at physical left.
final class NativeFinder extends TextureView implements TextureView.SurfaceTextureListener {
    private final CodeView parent;
    private final java.util.function.Consumer<SurfaceTexture> attach;
    private final Runnable lost;
    private double x,y,w=1,h=1;
    private int imageWidth,imageHeight;
    private boolean closed;

    NativeFinder(CodeView parent, java.util.function.Consumer<SurfaceTexture> attach, Runnable lost) {
        super(parent.getContext());
        this.parent=parent;
        this.attach=attach;
        this.lost=lost;
        setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
        setSurfaceTextureListener(this);
        parent.addView(this,0,new FrameLayout.LayoutParams(-1,-1));
    }

    void bounds(JSONObject rect) {
        x=part(rect,"x",0); y=part(rect,"y",0);
        w=Math.min(1-x,part(rect,"w",1)); h=Math.min(1-y,part(rect,"h",1));
        layoutImage();
    }

    private double part(JSONObject rect, String key, double fallback) {
        double v=rect.optDouble(key,fallback);
        return Double.isFinite(v)?Math.max(0,Math.min(1,v)):fallback;
    }

    void image(int width,int height) { imageWidth=width; imageHeight=height; layoutImage(); rotateImage(getWidth(),getHeight()); }

    void color(JSONArray elements) {
        Paint paint=new Paint();
        if(elements!=null && elements.length()==20) {
            float[] values=new float[20];
            for(int i=0;i<20;i++) {
                double v=elements.optDouble(i,0);
                if(!Double.isFinite(v))return;
                values[i]=(float)Math.min(255,Math.max(-255,v));
            }
            paint.setColorFilter(new ColorMatrixColorFilter(values));
        }
        setLayerPaint(paint);
    }

    private void layoutImage() {
        int pw=parent.getWidth(),ph=parent.getHeight();
        if (pw<=0 || ph<=0) return;
        double a=w*pw,b=h*ph;
        if(imageWidth>0 && imageHeight>0) {
            double scale=Math.min(a/imageWidth,b/imageHeight);
            a=imageWidth*scale; b=imageHeight*scale;
        }
        FrameLayout.LayoutParams lp=new FrameLayout.LayoutParams(Math.max(1,(int)Math.round(a)),Math.max(1,(int)Math.round(b)));
        lp.gravity=android.view.Gravity.TOP|android.view.Gravity.LEFT;
        lp.leftMargin=(int)Math.round(x*pw+(w*pw-a)/2);
        lp.topMargin=(int)Math.round(y*ph+(h*ph-b)/2);
        setLayoutParams(lp);
    }

    @Override protected void onSizeChanged(int w,int h,int oldW,int oldH) {
        super.onSizeChanged(w,h,oldW,oldH);
        rotateImage(w,h);
    }

    private void rotateImage(int w,int h) {
        int angle=getDisplay()==null?0:getDisplay().getRotation()*90;
        Matrix transform=new Matrix();
        if(angle%180!=0 && w>0 && h>0) transform.setScale((float)h/w,(float)w/h,w*.5f,h*.5f);
        transform.postRotate(-angle,w*.5f,h*.5f);
        setTransform(transform);
    }

    @Override public void onSurfaceTextureAvailable(SurfaceTexture t,int w,int h) { if(!closed)attach.accept(t); }
    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture t) { if(!closed)lost.run(); return true; }
    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture t,int w,int h) { }
    @Override public void onSurfaceTextureUpdated(SurfaceTexture t) { }
    void close() { closed=true; parent.removeView(this); }
}
