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
