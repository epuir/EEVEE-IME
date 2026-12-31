package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.InputStream;

final class CodeCameraChecks {
    static void run(Context app, Context test) throws Exception {
        check(CodeCamera.rotation(90, 90, false) == 0 && CodeCamera.rotation(90, 270, false) == 180
                && CodeCamera.rotation(270, 90, true) == 0 && CodeCamera.rotation(270, 0, true) == 270,
                "camera rotation");
        double[] back=CodeCamera.focus(.25,.125,90,false);
        double[] selfie=CodeCamera.focus(.25,.125,270,true);
        check(back[0]==.125 && back[1]==.75 && selfie[0]==.875 && selfie[1]==.75,"focus mapping");
        java.util.List<android.util.Size> sizes=CameraSpecs.sizes(new android.util.Size[]{
                new android.util.Size(640,480), new android.util.Size(1280,960),
                new android.util.Size(7680,4320),new android.util.Size(1920,1080)});
        check(CameraSpecs.exact(sizes,"7680x4320")==sizes.get(0)
                && CameraSpecs.exact(sizes,"6000x4000")==null
                && CameraSpecs.pick(sizes,1280,4.0/3).getHeight()==960,"native dimensions");
        android.util.Size full=new android.util.Size(8192,6144);
        java.util.List<android.util.Size> extra=CameraSpecs.mergeMaximum(sizes,
                java.util.Arrays.asList(full,new android.util.Size(640,480),full));
        check(extra.size()==1 && extra.get(0).equals(full) && sizes.get(0).equals(full) && sizes.size()==5,
                "maximum-resolution outputs and shared sensor sizes");
        check(!ProgramWindows.uses(CodeBook.example(app,"native-camera")),
                "camera-only example does not need the windows toolbar");
        String prompt=CodeBook.prompt(app,"做个能拍高清照片和录像的相机","");
        check(prompt.contains("ee.camera.preview") && prompt.contains("ee.camera.photo") &&
                prompt.contains("ee.camera.record") && prompt.contains("maxJpeg") &&
                prompt.contains(String.valueOf(CodeBook.LIMIT)), "native capture generation contract");
        check(prompt.contains("ee.camera.output(canvas)") && CodeBook.example(app,"prism").contains("ee.camera.output(view)"),
                "rendered images must use the native photo output");
        // Fixed test fixtures exercise the actual packaged CPU models without opening a camera.
        try (CodeVision local = new CodeVision(app)) {
            JSONObject pointer = analyze(local, test, "pointing_up.jpg", 1);
            JSONObject hand = pointer.getJSONArray("hands").getJSONObject(0);
            JSONArray points = hand.getJSONArray("points");
            check(points.length() == 21 && "point".equals(hand.getString("gesture")), "hand landmarks");
            check(points.getJSONObject(8).getDouble("y") < points.getJSONObject(0).getDouble("y")
                    && points.getJSONObject(8).getDouble("x") > .2
                    && points.getJSONObject(8).getDouble("x") < .8, "index finger direction");
            JSONObject portrait = analyze(local, test, "portrait.jpg", 2);
            JSONObject face = portrait.getJSONArray("faces").getJSONObject(0);
            check(face.getDouble("width") > .1 && face.getDouble("height") > .1
                    && face.getDouble("x") >= 0 && face.getDouble("y") >= 0 && face.getJSONArray("eyes").length() == 2
                    && face.getJSONObject("nose").getDouble("y") < face.getJSONObject("mouth").getDouble("y"), "face landmarks");
            JSONObject empty = new JSONObject();
            Bitmap black = Bitmap.createBitmap(360, 480, Bitmap.Config.ARGB_8888);
            try { local.recognize(black, empty); }
            finally { black.recycle(); }
            check(empty.getJSONArray("hands").length() == 0 && empty.getJSONArray("faces").length() == 0,
                    "no stale results");
        }
    }

    private static JSONObject analyze(CodeVision local, Context test, String file, int sample) throws Exception {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inSampleSize = sample;
        try (InputStream stream = test.getAssets().open("codevision/" + file)) {
            Bitmap bitmap = BitmapFactory.decodeStream(stream, null, options);
            check(bitmap != null, "fixture decoding");
            JSONObject result = new JSONObject();
            try { local.recognize(bitmap, result); }
            finally { bitmap.recycle(); }
            return result;
        }
    }

    private static void check(boolean condition, String detail) {
        if (!condition) throw new AssertionError("CodeCamera: " + detail);
    }
}
