package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.ImageFormat;
import android.graphics.Matrix;
import android.graphics.Rect;
import android.graphics.YuvImage;
import android.media.Image;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.nio.ByteBuffer;

/** Separate analysis path. Copy flexible YUV to NV21 by rows, let Android's JPEG codec handle colour. */
final class CameraFrames {
    private final Context app;
    private byte[] yuv, scratch;
    private final ByteArrayOutputStream jpeg = new ByteArrayOutputStream(192*1024);
    private CodeVision detector;
    private boolean failed;

    CameraFrames(Context app) { this.app = app; }

    private void copy(Image.Plane plane, int offset, int step, int left, int top, int w, int h) {
        ByteBuffer src = plane.getBuffer().duplicate();
        int stride = plane.getPixelStride();
        int start = src.position() + top * plane.getRowStride() + left * stride;
        int span = (w-1)*stride+1;
        if (scratch==null || scratch.length<span) scratch=new byte[span];
        for (int row=0; row<h; row++) {
            src.position(start + row*plane.getRowStride());
            if (step==1 && stride==1) {
                src.get(yuv,offset,w);
                offset+=w;
            } else {
                src.get(scratch,0,span);
                for (int i=0; i<span; i+=stride) { yuv[offset]=scratch[i]; offset+=step; }
            }
        }
    }

    String packet(Image image, int turn, boolean front, boolean vision) throws JSONException {
        Rect r = image.getCropRect();
        int w=r.width()&~1, h=r.height()&~1, count=w*h;
        if (yuv==null || yuv.length!=count*3/2) yuv=new byte[count*3/2];
        Image.Plane[] p=image.getPlanes();
        copy(p[0],0,1,r.left,r.top,w,h);
        copy(p[2],count,2,r.left/2,r.top/2,w/2,h/2);
        copy(p[1],count+1,2,r.left/2,r.top/2,w/2,h/2);
        long sum=0;
        for(int i=0; i<count; i+=31) sum+=yuv[i]&255;
        jpeg.reset();
        if (!new YuvImage(yuv,ImageFormat.NV21,w,h,null).compressToJpeg(new Rect(0,0,w,h),90,jpeg))
            throw new IllegalStateException("编码失败");
        byte[] bytes=jpeg.toByteArray();
        JSONObject packet=new JSONObject().put("width",turn%180==0?w:h).put("height",turn%180==0?h:w)
                .put("rotation",turn).put("front",front).put("brightness",sum/(255.0*((count+30)/31)))
                .put("src","data:image/jpeg;base64,"+Base64.encodeToString(bytes,Base64.NO_WRAP))
                .put("faces",new JSONArray()).put("hands",new JSONArray());
        if (vision && !failed) {
            Bitmap raw=null, upright=null;
            try {
                BitmapFactory.Options opts=new BitmapFactory.Options();
                opts.inSampleSize=1;
                while (Math.max(w,h)/opts.inSampleSize>800) opts.inSampleSize*=2;
                raw=BitmapFactory.decodeByteArray(bytes,0,bytes.length,opts);
                Matrix m=new Matrix();
                m.setRotate(turn);
                if(front)m.postScale(-1,1);
                upright=Bitmap.createBitmap(raw,0,0,raw.getWidth(),raw.getHeight(),m,true);
                if(detector==null)detector=new CodeVision(app);
                detector.recognize(upright,packet);
            } catch(RuntimeException | LinkageError | java.io.IOException error) {
                close();
                failed=true;
            } finally {
                if(upright!=null && upright!=raw)upright.recycle();
                if(raw!=null)raw.recycle();
            }
        } else if(!vision) { close(); failed=false; }
        packet.put("vision",vision && !failed);
        if(vision && failed)packet.put("visionError","本机识别暂不可用，画面仍可使用");
        return packet.toString();
    }

    void close() {
        if(detector!=null)detector.close();
        detector=null;
    }
}
