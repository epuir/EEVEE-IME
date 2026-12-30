package ime.eevee;

import android.content.Context;
import android.content.SharedPreferences;
import java.util.EnumSet;
import org.json.JSONObject;

/** A single bundled effect with no connection to terminal history or desktop services. */
public final class NativeScene {
    public static EffectView create(Context context, JSONObject effect) throws Exception {
        return create(context, effect, false, false);
    }

    public static boolean needsFrame(EffectView view) { return view.needsWallpaperFrame(); }

    /** Native weather uses the same calibrated horizontal tilt in all three presentation modes. */
    public static final class Wind implements SharedPreferences.OnSharedPreferenceChangeListener {
        private final SharedPreferences prefs;
        private final SensorStream stream;
        private final EffectView view;
        private final float base;
        private boolean visible;

        public Wind(EffectView view, JSONObject effect) {
            this.view = view;
            base = (float) effect.optDouble("wind", 0);
            Context context = view.getContext();
            prefs = context.getSharedPreferences("player", Context.MODE_PRIVATE);
            // A wallpaper is drawn directly into the surface and has no attached View display.
            stream = new SensorStream(context, null, (signal, values) -> {
                if (visible && values.length > 0) view.setWind(base + values[0]);
            });
        }

        public void visible(boolean on) {
            if (visible == on) return;
            visible = on;
            if (on) prefs.registerOnSharedPreferenceChangeListener(this);
            else prefs.unregisterOnSharedPreferenceChangeListener(this);
            update();
        }

        @Override public void onSharedPreferenceChanged(SharedPreferences preferences, String key) {
            if (key == null || key.equals("sensors")) update();
        }

        private void update() {
            if (visible && prefs.getBoolean("sensors", false)) stream.start(EnumSet.of(Signal.TILT));
            else {
                stream.stop();
                view.setWind(base);
            }
        }
    }

    public static EffectView create(Context context, JSONObject effect, boolean floating, boolean wallpaper)
            throws Exception {
        int sample = effect.getInt("sample");
        EffectProgram program = effect.has("design") ? EffectProgram.parse(effect.getString("design")) : null;
        EffectView view = new EffectView(context, new EffectView.Scene() {
            public int sample() { return sample; }
            public EffectProgram program() { return program; }
            public String hint() { return program == null ? "" : program.title; }
        }, floating, wallpaper);
        view.setClipToOutline(false);
        view.setSpeed((float) effect.getDouble("speed"));
        view.setIntensity((float) effect.getDouble("intensity"));
        view.setWind((float) effect.getDouble("wind"));
        return view;
    }
}
