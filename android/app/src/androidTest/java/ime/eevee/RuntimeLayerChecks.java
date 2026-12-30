package ime.eevee;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.view.MotionEvent;
import android.view.View;
import android.widget.FrameLayout;

import org.json.JSONException;
import org.json.JSONObject;

import java.io.IOException;

/** On the main thread with no attached window, device access or global services. */
final class RuntimeLayerChecks {
    static void run(Context context) {
        FrameLayout host = new FrameLayout(context);
        View content = new View(context);
        host.addView(content);
        Bitmap pixels = Bitmap.createBitmap(320, 480, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(pixels);
        RuntimeLayers layers = new RuntimeLayers(host);
        try {
            layers.set("effect", new JSONObject("""
                    {"layers":[{"shape":"dot","count":1,"trigger":"follow","speed":0,
                     "size":10,"glow":0,"colors":["#00FF00"]}]}
                    """));
            View effect = host.getChildAt(1);
            layers.set("filter", new JSONObject("""
                    {"layers":[{"type":"tint","color":"#FF0000"}],"strength":100}
                    """));
            View filter = host.getChildAt(1);
            check(filter instanceof ScreenFilterView && effect instanceof EffectView
                    && host.getChildAt(0) == content && host.getChildAt(2) == effect, "order");
            filter.layout(0, 0, 320, 480);
            effect.layout(0, 0, 320, 480);
            filter.draw(canvas);
            int tint = pixels.getPixel(50, 60);
            check(Color.red(tint) > 245 && Color.alpha(tint) > 0 && Color.alpha(tint) < 255, "local tint");
            layers.set("filter", new JSONObject().put("strength", 20));
            pixels.eraseColor(0);
            filter.draw(canvas);
            check(Color.alpha(pixels.getPixel(50, 60)) < Color.alpha(tint), "adjust filter");
            pixels.eraseColor(0);
            effect.draw(canvas);
            check(pixels.getPixel(0, 0) == 0 && pixels.getPixel(160, 225) == 0, "transparent, no demo");
            MotionEvent down = MotionEvent.obtain(0, 0, MotionEvent.ACTION_DOWN, 64, 110, 0);
            try {
                check(!effect.dispatchTouchEvent(down) && !filter.dispatchTouchEvent(down), "pass through");
                layers.touch(down);
            } finally { down.recycle(); }
            effect.draw(canvas);
            check(Color.green(pixels.getPixel(64, 110)) > 245, "touch position");
            layers.set("effect", new JSONObject().put("speed", 1.5).put("wind", .5));
            layers.point(200, 320, true);
            pixels.eraseColor(0);
            effect.draw(canvas);
            check(pixels.getPixel(64, 110) == 0 && Color.green(pixels.getPixel(200, 320)) > 245,
                    "held particle follows local coordinates after tuning");
            layers.point(0, 0, false);

            reject(layers, "filter", "{\"system\":{\"saturation\":0}}");
            reject(layers, "filter", "{\"layers\":[{\"type\":\"glow\",\"signal\":\"LIGHT\"}]}");
            reject(layers, "filter", "{\"strength\":100.1}");
            reject(layers, "effect", "{\"speed\":3}");
            reject(layers, "effect", "{\"layers\":[{\"shape\":\"bad\"}]}");
            reject(layers, "effect", "{\"preset\":\"unknown\"}");
            reject(layers, "effect", "{\"clear\":true,\"preset\":\"stars\"}");
            check(host.getChildCount() == 3 && host.getChildAt(1) == filter && host.getChildAt(2) == effect,
                    "invalid commands preserve both layers");
            layers.set("filter", new JSONObject().put("clear", true));
            check(host.getChildCount() == 2 && host.getChildAt(1) == effect, "clear one layer");
            layers.set("filter", new JSONObject().put("preset", "海盐微光"));
            layers.set("effect", new JSONObject().put("preset", "petals"));
            check(host.getChildCount() == 3 && effect.getParent() == null, "replace scene");
        } catch (IOException | JSONException failure) {
            throw new AssertionError(failure);
        } finally {
            layers.close();
            pixels.recycle();
        }
        layers.close();
        check(host.getChildCount() == 1 && host.getChildAt(0) == content, "release");
    }

    private static void reject(RuntimeLayers layers, String op, String args) throws JSONException {
        try {
            layers.set(op, new JSONObject(args));
            throw new AssertionError("accepted " + args);
        } catch (IOException expected) {
            check(expected.getMessage() != null && !expected.getMessage().isEmpty(), "error detail");
        }
    }

    private static void check(boolean ok, String detail) {
        if (!ok) throw new AssertionError("Runtime layers " + detail);
    }
}
