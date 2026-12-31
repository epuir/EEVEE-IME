package ime.eevee;

import android.animation.TimeInterpolator;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.util.Base64;
import android.widget.FrameLayout;
import org.json.JSONArray;
import org.json.JSONException;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/** A desktop layer supplies numbers, never Views or executable code, to the native pager. */
final class LauncherPageTransform implements TimeInterpolator {
    // Same layout as pageTracks in host.html: duration, easing, then +/- direction x out/in.
    private static final int STEPS = 48, SAMPLES = STEPS + 1, FIELDS = 13;
    private static final int BYTES = 4 * (1 + SAMPLES + 4 * SAMPLES * FIELDS);
    private static final float[] MIN = {-2,-2,.05f,.05f,-720,-720,-720,0,0,0,2,0,-1};
    private static final float[] MAX = { 2, 2,   2,   2, 720, 720, 720,1,1,1,24,.65f,1};

    final float duration;
    private final float[] easing = new float[SAMPLES];
    private final float[] data = new float[4 * SAMPLES * FIELDS];

    LauncherPageTransform(String encoded) {
        if (encoded.length() != (BYTES+2)/3*4) throw new IllegalArgumentException();
        byte[] bytes = Base64.decode(encoded, Base64.NO_WRAP);
        if (bytes.length != BYTES) throw new IllegalArgumentException();
        ByteBuffer buffer = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN);
        duration = read(buffer,0,1500);
        for (int i=0; i<SAMPLES; i++) easing[i] = read(buffer,-1,1);
        if (easing[0] < 0) {
            for (int i=0; i<SAMPLES; i++) easing[i] = 1-(float)Math.pow(1-i/(float)STEPS,2.5);
        }
        easing[0] = 0;
        easing[STEPS] = 1;
        for (int i=0; i<data.length; i++) data[i] = read(buffer,MIN[i%FIELDS],MAX[i%FIELDS]);
    }

    private static float read(ByteBuffer buffer, float min, float max) {
        float value = buffer.getFloat();
        if (!Float.isFinite(value)) throw new IllegalArgumentException();
        return Math.max(min,Math.min(max,value));
    }

    @Override public float getInterpolation(float t) {
        float u = Math.max(0, Math.min(1,t))*STEPS;
        int i = Math.min(STEPS-1,(int)u);
        return Math.max(0,easing[i]+(easing[i+1]-easing[i])*(u-i));
    }

    /** Last complete pair of live JS poses. A late reply cannot affect a new swipe. */
    static final class Live {
        private static final float[] LOW = {-2,-2,-720,-720,-720,.05f,0,-.65f};
        private static final float[] HIGH = {2,2,720,720,720,2,1,.65f};
        private final float[] pair = new float[16];
        private int ticket;
        int version;

        void update(int turn, JSONArray values) throws JSONException {
            if (values.length()!=16) throw new JSONException("invalid page frame");
            for (int i=0; i<16; i++)
                pair[i]=DesktopEngine.bounded(values,i,1,LOW[i%8],HIGH[i%8]);
            ticket=turn;
            version++;
        }

        private void add(float[] v, boolean incoming, float progress) {
            // Blend away the asynchronous contribution at both ends. The native track
            // owns the landing, even when a renderer misses the last few frames.
            float k = Math.min(1,Math.min(progress,1-progress)*12);
            int i = incoming ? 8 : 0;
            v[0] += pair[i]*k;
            v[1] += pair[i+1]*k;
            v[4] += pair[i+2]*k;
            v[5] += pair[i+3]*k;
            v[6] += pair[i+4]*k;
            float scale = 1+(pair[i+5]-1)*k;
            v[2] *= scale;
            v[3] *= scale;
            v[9] *= 1+(pair[i+6]-1)*k;
            v[11] += pair[i+7]*k;
            for (int j=0;j<FIELDS;j++) v[j]=Math.max(MIN[j], Math.min(MAX[j],v[j]));
        }
    }

    private static final float[] FLAT = {0,0,1,1,0,0,0,.5f,.5f,1,4,0,0};

    // No per-frame allocations, bridge calls, screenshot textures or re-layout.
    static void apply(Sheet page, boolean incoming, float offset, int width, int top, int height,
                      LauncherPageTransform base, Live live, int ticket) {
        int track = (offset < 0 ? 0 : 2) + (incoming ? 1 : 0);
        float t = Math.min(1,Math.abs(offset)/width)*STEPS;
        int i = Math.min(STEPS-1,(int)t);
        int first = (track*SAMPLES+i)*FIELDS;
        float[] v = page.pose;
        if (base==null) {
            System.arraycopy(FLAT,0,v,0,FIELDS);
            v[0]=offset/width+(incoming ? offset<0 ? 1 : -1 : 0);
        } else for (int j=0; j<FIELDS; j++) {
            float start = base.data[first+j];
            v[j] = start+(base.data[first+j+FIELDS]-start)*(t-i);
        }
        if (live!=null && live.ticket==ticket && live.version!=0) live.add(v,incoming,t/STEPS);
        page.transformed = true;
        page.setPivotX(v[7]*width);
        page.setPivotY(top+v[8]*height);
        page.setTranslationX(v[0]*width);
        page.setTranslationY(v[1]*height);
        page.setScaleX(v[2]);
        page.setScaleY(v[3]);
        page.setRotation(v[4]);
        // Camera perspective uses a 72-unit projection. Normalize View's density-scaled
        // distance so the same curve has the same apparent depth on different phones.
        page.setCameraDistance(Math.max(width*v[10],height*1.5f)*page.cameraUnits);
        page.setRotationX(v[5]);
        page.setRotationY(v[6]);
        page.setAlpha(v[9]);
        // Never lift a sheet above the fixed search, dock, dots or drag handle.
        page.setTranslationZ(v[12]-1);
        page.shade(Math.round(255*v[11]), top, height);
    }

    @android.annotation.SuppressLint("ViewConstructor")
    static final class Sheet extends FrameLayout {
        private final float[] pose = new float[FIELDS];
        private final Paint shadow = new Paint();
        private final float cameraUnits;
        private int top, bottom;
        private boolean transformed;
        private Sheet mirror;

        Sheet(Context context) {
            super(context);
            cameraUnits = getResources().getDisplayMetrics().densityDpi / 72f;
            shadow.setAlpha(0);
        }

        void flat(float x) {
            setTranslationX(x);
            if (!transformed) return;
            transformed = false;
            setTranslationY(0);
            setTranslationZ(0);
            setScaleX(1);
            setScaleY(1);
            setRotation(0);
            setRotationX(0);
            setRotationY(0);
            setAlpha(1);
            shade(0,0,0);
            mirror(null);
        }

        void mirror(Sheet source) {
            if (mirror == source) return;
            mirror = source;
            invalidate();
        }

        private void shade(int alpha, int y, int h) {
            if (shadow.getAlpha()==alpha && top==y && bottom==y+h) return;
            shadow.setAlpha(alpha);
            top=y;
            bottom=y+h;
            invalidate();
        }

        // Only in the single-page private preview. Reuse the existing child display lists
        // without mounting a second widget, copying its data or creating a real page.
        private void content(Canvas canvas) { super.dispatchDraw(canvas); }

        @Override protected void dispatchDraw(Canvas canvas) {
            if (mirror == null) content(canvas);
            else mirror.content(canvas);
            if (shadow.getAlpha()!=0) canvas.drawRect(0,top,getWidth(),bottom,shadow);
        }
    }
}
