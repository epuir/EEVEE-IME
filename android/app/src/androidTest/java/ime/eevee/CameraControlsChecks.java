package ime.eevee;

import android.content.Context;
import android.graphics.Rect;
import android.hardware.camera2.CameraManager;
import android.hardware.camera2.params.MeteringRectangle;
import android.util.Range;

import org.json.JSONArray;
import org.json.JSONObject;

/** Exercises the desktop/phone lens contract without opening any camera or requesting permission. */
final class CameraControlsChecks {
    static void run(Context context) throws Exception {
        Range<Integer> bounds = new Range<>(-9, 9);
        check(CameraControls.evSteps(-1.33, bounds, 1d / 3) == -4, "signed EV conversion");
        check(CameraControls.evSteps(1e200, bounds, 1d / 3) == 9
                && CameraControls.evSteps(-1e200, bounds, 1d / 3) == -9, "clamp before narrowing");

        Rect active = new Rect(0, 0, 4032, 3024);
        Rect half = CameraControls.crop(active, 2f);
        check(half.equals(new Rect(1008, 756, 3024, 2268)), "legacy 2x crop");
        check(CameraControls.crop(active, 1f).equals(active), "full sensor at 1x");
        for (Rect field : new Rect[]{active, half, new Rect(10, 3, 11, 4)}) {
            for (float x : new float[]{0, .5f, 1}) for (float y : new float[]{0, .5f, 1}) {
                MeteringRectangle area = CameraControls.region(field, x, y);
                Rect r = area.getRect();
                check(!r.isEmpty() && field.contains(r), "metering inside crop");
                check(x != 0 || r.left == field.left, "left edge");
                check(y != 1 || r.bottom == field.bottom, "bottom edge");
            }
        }

        CameraManager cameras = context.getSystemService(CameraManager.class);
        if (cameras == null) return;
        for (String id : cameras.getCameraIdList()) {
            CameraControls controls = new CameraControls(cameras.getCameraCharacteristics(id));
            JSONObject caps = controls.capabilities();
            for (String name : new String[]{"zoom", "ev", "iso", "exposureNs", "focusDistance"}) {
                JSONArray range = caps.getJSONArray(name);
                check(range.length() == 2 && range.getDouble(0) <= range.getDouble(1), "range " + name);
            }
            check(caps.getJSONArray("zoom").getDouble(0) > 0, "positive zoom");
            check((caps.getJSONArray("iso").getInt(1) > 0)
                    == (caps.getJSONArray("exposureNs").getLong(1) > 0), "manual exposure pair");
            check(caps.getJSONArray("wb") != null && caps.getJSONArray("effect") != null, "mode inventory");
            check(!controls.triggerFocus(), "default AF");
            controls.update(new JSONObject().put("focusX", .7).put("focusY", "0.5"));
            check(!controls.triggerFocus(), "ignore invalid coordinate");
            JSONObject tap = new JSONObject().put("focusX", -.2).put("focusY", 1e200);
            controls.update(tap);
            controls.update(new JSONObject().put("zoom", 1e200).put("ev", -1e200)
                    .put("iso", 1e200).put("exposureNs", 1e200).put("effect", "unknown"));
            check(controls.triggerFocus() == caps.getBoolean("focus"), "one-shot tap");
            check(!controls.triggerFocus(), "AF not repeated");
            controls.update(tap);
            controls.update(new JSONObject().put("reset", true));
            check(!controls.triggerFocus(), "reset cancels trigger");
            check(controls.capabilities().toString().equals(caps.toString()), "lens metadata not mutated");
        }
    }

    private static void check(boolean ok, String label) {
        if (!ok) throw new AssertionError("CameraControls: " + label);
    }
}
